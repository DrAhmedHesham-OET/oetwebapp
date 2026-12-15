using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiPipeline;

public sealed record AiCreditScenarioRow(string Id, string Title, bool Passed, string Expected, string Actual);

public sealed record AiCreditScenarioResult(
    DateTimeOffset RanAt, int Passed, int Failed, IReadOnlyList<AiCreditScenarioRow> Rows, IReadOnlyList<string> NotCovered);

/// <summary>
/// Credit scenario self-check (owner decision register of 10 Dec 2026, section B "Scenario QA"; AGENTS.md carve-out). It feeds invented
/// grants and invented usage rows through the REAL pricing arithmetic (<see cref="AiCreditCalculator.PriceCoreAsync"/>), the REAL
/// guard decision (<see cref="AiCreditGuard.Decide"/>), the REAL alert rule (<see cref="AiCreditGuard.AlertLevelsReached"/>) and the REAL
/// plan transformation (<see cref="AiCreditGuard.Transform"/>), at the owner's reserve $5 / floor $3 boundaries. It reads only the four
/// credit-guard tunables, writes nothing, calls no provider, touches no usage row and never runs on a schedule or in CI. What it cannot
/// prove (provider faults, the balance cache) is listed in <see cref="AiCreditScenarioResult.NotCovered"/>, never reported as passed.
/// </summary>
public static class AiCreditScenarioSelfCheck
{
    private const string Api = AiPipelineDefaults.ClaudeApiProvider;
    private const decimal Reserve = 5m;
    private const decimal Floor = 3m;
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 10, 12, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T30 = new(2026, 12, 27, 10, 12, 0, TimeSpan.Zero);

    private static string F(decimal v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static AiCreditGrant Grant(string id, decimal usd, DateTimeOffset start, DateTimeOffset? end,
        decimal? consoleUsd = null, DateTimeOffset? consoleAt = null)
        => new()
        {
            Id = id,
            ProviderCode = Api,
            Kind = AiCreditGrantKinds.ApiCredit,
            GrantUsd = usd,
            StartsAt = start,
            ExpiresAt = end,
            ConsoleBalanceUsd = consoleUsd,
            ConsoleBalanceAt = consoleAt,
            CreatedAt = start,
            CreatedByAdminId = "self-check",
            CreatedByAdminName = "self-check",
        };

    /// <summary>The ledger stand-in: the sum of fixture usage in [since, until), the same bounds the real ledger uses.</summary>
    private static Func<DateTimeOffset?, DateTimeOffset?, Task<decimal>> Spend(params (DateTimeOffset At, decimal Usd)[] usage)
        => (since, until) => Task.FromResult(usage
            .Where(u => (since is null || u.At >= since) && (until is null || u.At < until))
            .Sum(u => u.Usd));

    private static async Task<List<AiCreditBalance>> PriceAll(
        IEnumerable<AiCreditGrant> grants, DateTimeOffset asOf, Func<DateTimeOffset?, DateTimeOffset?, Task<decimal>> spend)
    {
        var result = new List<AiCreditBalance>();
        foreach (var window in AiCreditCalculator.Windows(grants, asOf))
            result.Add(await AiCreditCalculator.PriceCoreAsync(window, asOf, true, spend));
        return result;
    }

    /// <summary>The balance the guard acts on: the latest window that has started, as <see cref="AiCreditCalculator.LatestAsync"/> picks it.</summary>
    private static async Task<AiCreditBalance?> Latest(
        IEnumerable<AiCreditGrant> grants, DateTimeOffset asOf, Func<DateTimeOffset?, DateTimeOffset?, Task<decimal>> spend)
    {
        var window = AiCreditCalculator.Windows(grants, asOf).LastOrDefault(w => w.Start <= asOf);
        return window is null ? null : await AiCreditCalculator.PriceCoreAsync(window, asOf, true, spend);
    }

    private static AiPipelinePlan Plan(string stageKey, params string[] providers)
        => new(stageKey, true, 1, AiPipelineSource.Saved,
            providers.Select((p, i) => new AiPipelineResolvedHop(i, p, "model", 1, 60, "high")).ToList(), []);

    private static AiPipelinePlan GradingPlan(params string[] providers) => Plan(AiPipelineStageKeys.WritingGrade, providers);

    private static string Order(AiPipelinePlan plan) => string.Join(" > ", plan.Hops.Select(h => h.Provider));

    private static AiCreditGuardState State(AiCreditGuardMode mode, decimal remaining, DateTimeOffset asOf, DateTimeOffset? expires = null)
        => new(mode != AiCreditGuardMode.None, mode, Api, "fixture", 30m, 30m - remaining, remaining, Reserve, Floor, T0, asOf, expires);

    private static AiPipelinePlan Apply(AiPipelinePlan plan, AiCreditGuardState state)
        => AiCreditGuard.Transform(plan, state, Api, AiPipelineDefaults.MaxProvider, NullLogger.Instance);

    private const string Max = AiPipelineDefaults.MaxProvider;
    private const string Gem = AiPipelineDefaults.GeminiProvider;
    private const string Codex = AiPipelineDefaults.CodexProvider;
    private const string Zai = AiPipelineDefaults.ZaiProvider;

    public static async Task<AiCreditScenarioResult> RunAsync()
    {
        var rows = new List<AiCreditScenarioRow>();
        void Row(string id, string title, string expected, string actual)
            => rows.Add(new AiCreditScenarioRow(id, title, string.Equals(expected, actual, StringComparison.Ordinal), expected, actual));

        var apiFirst = GradingPlan(Api, Max, Gem);
        var apiFirstOrder = Order(apiFirst);
        var demotedOrder = $"{Max} > {Api} > {Gem}";
        var droppedOrder = $"{Max} > {Gem}";

        try
        {
            // A1: the deployed thresholds are the owner's.
            Row("A1", "Effective reserve, floor and alert levels in force",
                "reserve 5, floor 3, early alert 7, urgent alert 5",
                $"reserve {F((decimal)Tunables.AiCreditGuardReserveUsd.Value)}, floor {F((decimal)Tunables.AiCreditGuardFloorUsd.Value)}, "
                + $"early alert {F((decimal)Tunables.AiCreditGuardAlertEarlyUsd.Value)}, urgent alert {F((decimal)Tunables.AiCreditGuardAlertUrgentUsd.Value)}");

            // S01 normal funded API: $30 grant, $10 used.
            var funded = new[] { Grant("g1", 30m, T0, T30) };
            var b1 = (await Latest(funded, T0.AddDays(5), Spend((T0.AddDays(1), 10m))))!;
            var d1 = AiCreditGuard.Decide(b1, Reserve, Floor);
            Row("S01", "Funded API above the reserve keeps the saved API-first order",
                $"remaining 20, mode None, {apiFirstOrder}",
                $"remaining {F(d1.Remaining)}, mode {d1.Mode}, {Order(Apply(apiFirst, State(d1.Mode, d1.Remaining, T0.AddDays(5))))}");

            // S02 reserve boundary: 5.01 left stays first, exactly 5.00 left prefers the subscription route.
            var above = (await Latest(funded, T0.AddDays(5), Spend((T0.AddDays(1), 24.99m))))!;
            var atReserve = (await Latest(funded, T0.AddDays(5), Spend((T0.AddDays(1), 25m))))!;
            var dAbove = AiCreditGuard.Decide(above, Reserve, Floor);
            var dAt = AiCreditGuard.Decide(atReserve, Reserve, Floor);
            Row("S02", "Reserve boundary: 5.01 left = None, exactly 5.00 left = Demoted behind Claude Max",
                $"None {apiFirstOrder} | Demoted {demotedOrder}",
                $"{dAbove.Mode} {Order(Apply(apiFirst, State(dAbove.Mode, dAbove.Remaining, T0.AddDays(5))))} | {dAt.Mode} {Order(Apply(apiFirst, State(dAt.Mode, dAt.Remaining, T0.AddDays(5))))}");

            // S03 floor boundary: 3.01 left is still demoted, exactly 3.00 left drops the API hop.
            var aboveFloor = (await Latest(funded, T0.AddDays(5), Spend((T0.AddDays(1), 26.99m))))!;
            var atFloor = (await Latest(funded, T0.AddDays(5), Spend((T0.AddDays(1), 27m))))!;
            var dAboveFloor = AiCreditGuard.Decide(aboveFloor, Reserve, Floor);
            var dAtFloor = AiCreditGuard.Decide(atFloor, Reserve, Floor);
            Row("S03", "Floor boundary: 3.01 left = Demoted, exactly 3.00 left = Skipped (API hop removed)",
                $"Demoted {demotedOrder} | Skipped {droppedOrder}",
                $"{dAboveFloor.Mode} {Order(Apply(apiFirst, State(dAboveFloor.Mode, dAboveFloor.Remaining, T0.AddDays(5))))} | {dAtFloor.Mode} {Order(Apply(apiFirst, State(dAtFloor.Mode, dAtFloor.Remaining, T0.AddDays(5))))}");

            // S04 no grant: nothing to price, and the unverified state never runs the paid API first.
            var none = await Latest(Array.Empty<AiCreditGrant>(), T0, Spend());
            Row("S04", "No grant recorded: no balance, and the API hop is left out (never assumed free; Claude Max then Gemini serve)",
                $"no balance, {droppedOrder}",
                $"{(none is null ? "no balance" : "a balance")}, {Order(Apply(apiFirst, State(AiCreditGuardMode.Unverified, 0m, T0)))}");

            // S05 overlap: a renewed grant starts on 10 Dec while the first runs to 27 Dec. Each usage row counts once.
            var dec10 = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
            var overlap = new[] { Grant("a", 30m, T0, T30), Grant("b", 30m, dec10, dec10.AddDays(30)) };
            var overlapUsage = Spend((new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), 10m), (new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero), 5m));
            var ov = await PriceAll(overlap, dec10.AddDays(2), overlapUsage);
            Row("S05", "Overlapping grants: usage counted once, older credit forfeited, only the newer grant is live",
                "a superseded spent 10 forfeited 20; b live spent 5 remaining 25; total counted 15",
                $"a {(ov[0].Window.Superseded ? "superseded" : "not superseded")} spent {F(ov[0].SpentUsd)} forfeited {F(ov[0].ForfeitedUsd)}; "
                + $"b {(ov[1].Window.Current && !ov[1].Window.Expired ? "live" : "not live")} spent {F(ov[1].SpentUsd)} remaining {F(ov[1].RemainingUsd)}; total counted {F(ov.Sum(b => b.SpentUsd))}");

            // S06 expiry: one minute after the recorded expiry the grant is exhausted; the minute before it is not.
            var before = (await Latest(funded, T30.AddMinutes(-1), Spend()))!;
            var after = (await Latest(funded, T30.AddMinutes(1), Spend()))!;
            var dBefore = AiCreditGuard.Decide(before, Reserve, Floor);
            var dAfter = AiCreditGuard.Decide(after, Reserve, Floor);
            Row("S06", "Expiry is the exact instant: one minute before = None, one minute after = Skipped",
                $"None {apiFirstOrder} | Skipped {droppedOrder}",
                $"{dBefore.Mode} {Order(Apply(apiFirst, State(dBefore.Mode, dBefore.Remaining, T30)))} | {dAfter.Mode} {Order(Apply(apiFirst, State(dAfter.Mode, dAfter.Remaining, T30)))}");

            // S07 rollover and confirmed renewal: the new grant starts exactly when the old expires. Nothing carries over.
            var renewed = new[] { Grant("old", 30m, T0, T30), Grant("new", 30m, T30, T30.AddDays(31)) };
            var renewUsage = Spend((T0.AddDays(2), 12m), (T30.AddHours(1), 4m));
            var rn = await PriceAll(renewed, T30.AddHours(2), renewUsage);
            var rnLatest = (await Latest(renewed, T30.AddHours(2), renewUsage))!;
            var dRenew = AiCreditGuard.Decide(rnLatest, Reserve, Floor);
            Row("S07", "Renewal at the expiry instant: old credit forfeited (not carried), new grant priced alone, API-first restored",
                $"old expired forfeited 18; new live remaining 26; None {apiFirstOrder}",
                $"old {(rn[0].Window.Expired ? "expired" : "not expired")} forfeited {F(rn[0].ForfeitedUsd)}; "
                + $"new {(rn[1].Window.Current && !rn[1].Window.Expired ? "live" : "not live")} remaining {F(rn[1].RemainingUsd)}; "
                + $"{dRenew.Mode} {Order(Apply(apiFirst, State(dRenew.Mode, dRenew.Remaining, T30.AddHours(2))))}");

            // S08 no renewal recorded: the expired grant stays exhausted until a genuine new grant is recorded.
            var lapsed = (await Latest(new[] { Grant("old", 30m, T0, T30) }, T30.AddDays(2), Spend()))!;
            var dLapsed = AiCreditGuard.Decide(lapsed, Reserve, Floor);
            Row("S08", "No new grant after expiry: still exhausted (renewal is never assumed from a cadence)",
                $"Skipped {droppedOrder}",
                $"{dLapsed.Mode} {Order(Apply(apiFirst, State(dLapsed.Mode, dLapsed.Remaining, T30.AddDays(2))))}");

            // S09 duplicate grant events: the same grant recorded twice must not double the credit or the usage.
            var twin = new[] { Grant("dup-1", 30m, T0, T30), Grant("dup-2", 30m, T0, T30) };
            var tw = await PriceAll(twin, T0.AddDays(3), Spend((T0.AddDays(1), 7m)));
            var twLive = tw.Where(b => b.Window.Current && !b.Window.Expired).ToList();
            Row("S09", "Duplicate grant events: one live window, usage counted once",
                "live windows 1, total spent 7, live remaining 23",
                $"live windows {twLive.Count}, total spent {F(tw.Sum(b => b.SpentUsd))}, live remaining {F(twLive.Sum(b => b.RemainingUsd))}");

            // S10 Console anchor: a provider-confirmed reading replaces the ledger estimate from its own instant.
            var readAt = T0.AddDays(2);
            var anchored = (await Latest(new[] { Grant("c", 30m, T0, T30, 20m, readAt) }, T0.AddDays(4),
                Spend((T0.AddDays(1), 8m), (readAt.AddHours(1), 2m))))!;
            Row("S10", "Console reading anchors the balance: reading minus usage since it",
                "console_anchored, remaining 18",
                $"{anchored.Basis}, remaining {F(anchored.RemainingUsd)}");

            // S11 spend beyond the grant is uncovered payable cost, never hidden.
            var over = (await Latest(funded, T0.AddDays(5), Spend((T0.AddDays(1), 35m))))!;
            var dOver = AiCreditGuard.Decide(over, Reserve, Floor);
            Row("S11", "Spend above the grant: covered 30, uncovered 5, guard Skipped",
                "covered 30, uncovered 5, Skipped",
                $"covered {F(over.CoveredUsd)}, uncovered {F(over.UncoveredUsd)}, {dOver.Mode}");

            // S12 alerts: the $7 early and $5 urgent levels fire at their own boundaries only.
            static string Levels(decimal remaining) => string.Join(",", AiCreditGuard.AlertLevelsReached(remaining, 7m, 5m).Select(l => l.Label));
            Row("S12", "Remaining-dollar alerts: none above 7, early at 7.00, early and urgent at 5.00, none when switched off",
                "[] | EARLY WARNING | EARLY WARNING,URGENT | []",
                $"[{Levels(7.01m)}] | {Levels(7m)} | {Levels(5m)} | [{string.Join(",", AiCreditGuard.AlertLevelsReached(1m, 0m, 0m).Select(l => l.Label))}]");

            // S13 a saved order that already puts Claude Max first is never reordered by the reserve (Demoted), but an exhausted or
            // unverified credit still removes the API hop behind it (no chargeable usage while credit is exhausted or unverified).
            var maxFirst = GradingPlan(Max, Api, Gem);
            Row("S13", "Max already first: Demoted leaves the order, Skipped and Unverified still drop the API hop behind it",
                $"{Order(maxFirst)} | {Max} > {Gem} | {Max} > {Gem}",
                $"{Order(Apply(maxFirst, State(AiCreditGuardMode.Demoted, 4m, T0)))} | {Order(Apply(maxFirst, State(AiCreditGuardMode.Skipped, 0m, T0)))} | {Order(Apply(maxFirst, State(AiCreditGuardMode.Unverified, 0m, T0)))}");

            // S14 Max unavailable (not in the plan) and the API unusable: Gemini is what is left.
            var noMax = GradingPlan(Api, Gem);
            Row("S14", "Credit exhausted and no Claude Max hop usable: the run falls to Gemini, never to the paid API",
                Gem,
                Order(Apply(noMax, State(AiCreditGuardMode.Skipped, 0m, T0))));

            // S15 secondary reviewer: the paid API fallback follows the same credit guard; the Codex seats and the order are untouched.
            var reviewerPlan = Plan(AiPipelineStageKeys.WritingReview, Codex, Api, Zai);
            var reviewerOrder = Order(reviewerPlan);
            Row("S15", "Reviewer plan: None and Demoted keep the saved order; Skipped, Unverified and expired drop only the API fallback",
                $"{reviewerOrder} | {reviewerOrder} | {Codex} > {Zai} | {Codex} > {Zai}",
                $"{Order(Apply(reviewerPlan, State(AiCreditGuardMode.None, 20m, T0)))} | {Order(Apply(reviewerPlan, State(AiCreditGuardMode.Demoted, 4m, T0)))} | "
                + $"{Order(Apply(reviewerPlan, State(AiCreditGuardMode.Skipped, 0m, T0)))} | {Order(Apply(reviewerPlan, State(AiCreditGuardMode.Unverified, 0m, T0)))}");

            // S16 the automatic return: the first run after a grant with usable credit is recorded is API-first again, with no other trigger.
            var drained = (await Latest(funded, T0.AddDays(5), Spend((T0.AddDays(1), 30m))))!;
            var dDrained = AiCreditGuard.Decide(drained, Reserve, Floor);
            var topUp = new[] { Grant("g1", 30m, T0, T30), Grant("g2", 30m, T0.AddDays(5), T30.AddDays(30)) };
            var back = (await Latest(topUp, T0.AddDays(5).AddMinutes(1), Spend((T0.AddDays(1), 30m))))!;
            var dBack = AiCreditGuard.Decide(back, Reserve, Floor);
            Row("S16", "Automatic return: exhausted credit drops the API hop; a newly recorded grant restores API-first on the next run",
                $"Skipped {droppedOrder} | None {apiFirstOrder}",
                $"{dDrained.Mode} {Order(Apply(apiFirst, State(dDrained.Mode, dDrained.Remaining, T0.AddDays(5))))} | "
                + $"{dBack.Mode} {Order(Apply(apiFirst, State(dBack.Mode, dBack.Remaining, T0.AddDays(5).AddMinutes(1))))}");

            // S17 one Claude Max account: the retired second account is refused by the tunable's default, the primary never is.
            Row("S17", "One Claude Max account only: the second account code is retired, the primary is not",
                "retired writing-claude-sub-2 | not retired writing-claude-sub",
                $"{(AiPipelineDefaults.IsRetired(AiPipelineDefaults.MaxProvider2) ? "retired" : "not retired")} {AiPipelineDefaults.MaxProvider2} | "
                + $"{(AiPipelineDefaults.IsRetired(Max) ? "retired" : "not retired")} {Max}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            rows.Add(new AiCreditScenarioRow("ERR", "A scenario threw", false, "no exception", $"{ex.GetType().Name}: {ex.Message}"));
        }

        var passed = rows.Count(r => r.Passed);
        return new AiCreditScenarioResult(
            DateTimeOffset.UtcNow, passed, rows.Count - passed, rows,
            [
                "Failed or revoked provider key, provider timeout, rate limit and unavailable subscription: answered by the grading chain's typed-error failover (WritingGradeChain, SharedReviewerRunner). Proving them needs provider fault injection in an isolated environment; this self-check does not simulate a provider.",
                "Balance cache refresh (60 s, dropped by InvalidateCache on every grant write): behaviour of the running process, not a pure rule.",
                "Alert once per grant and level: enforced by the unique index UX_AiBudgetAlerts_Scope_PeriodKey_ThresholdPct and INSERT ... ON CONFLICT DO NOTHING. Structural; not exercised here because it would write an alert row.",
                "Grant, remaining, covered and uncovered figures across Admin, daily email, PDF, CSV, cost dashboard, Command Centre and the runtime guard: compared on production by the credit audit harness (phase reconcile), because that needs the live ledger.",
            ]);
    }
}

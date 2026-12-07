using System.Globalization;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.FreePractice;

public sealed record FreePracticeCheckRow(string Id, string Scenario, bool Passed, string Detail);

public sealed record FreePracticeSelfCheckReport(
    DateTimeOffset GeneratedAt,
    int Passed,
    int Failed,
    IReadOnlyList<FreePracticeCheckRow> Rows);

/// <summary>
/// On-demand, admin-only proof of the Free Practice Campaign's rules (owner-requested carve-out, 10 and 11 Nov 2026; never CI, never a
/// schedule, writes nothing, calls no provider). It runs the briefs' own examples through the REAL pure rules
/// (<see cref="FreePracticeRules"/>, <see cref="FreePracticeLimit"/>) that the gatekeeper applies. The ids W01..W12 and AUD-01..AUD-08
/// are the 11 Nov 2026 brief's own gates where the gate is a pure rule; the earlier numbers are the 10 Nov 2026 brief's. FS-01 and FS-02
/// are the later 11 Nov 2026 "Final UI and Logic Updates" rows: no Free Mock Sample beside the campaign pool.
/// Scenarios that need real attempts on a live account (double click, two devices, paper resubmission, live Speaking, a real paid
/// wallet) stay manual UAT: the service makes them safe with a unique ledger key and a per-account lock, which a pure check cannot show.
/// </summary>
internal static class FreePracticeSelfCheck
{
    private static readonly TimeSpan Span = TimeSpan.FromHours(24);

    /// <summary>The owner's 11 Nov 2026 policy: six units, Listening 1, Reading 1, Letter 2, Card 2, two-card exam 4.</summary>
    private static readonly FreePracticePolicy Six = FreePracticePolicy.Weighted(2, 6, Span);

    private const string L = FreePracticeSkills.Listening;
    private const string R = FreePracticeSkills.Reading;
    private const string W = FreePracticeSkills.Writing;
    private const string S = FreePracticeSkills.Speaking;

    private static DateTimeOffset Utc(int day, int hour, int minute, int second = 0)
        => new(2026, 11, day, hour, minute, second, TimeSpan.Zero);

    /// <summary>One simulated account: spends units through the real rule, remembers the window and its ledger.</summary>
    private sealed class Sim
    {
        private readonly Dictionary<int, FreePracticePolicy> policies = new() { [1] = FreePracticePolicy.Launch, [2] = Six };

        public FreePracticePolicy Current { get; private set; }
        public TimeZoneInfo? Zone;
        public bool Paid;
        public FreePracticeWindowState? Window;
        public readonly List<(string Skill, int Units, DateTimeOffset At)> Ledger = [];

        public Sim(int currentVersion = 2) => Current = policies[currentVersion];

        public void Adopt(FreePracticePolicy policy)
        {
            policies[policy.Version] = policy;
            Current = policy;
        }

        public FreePracticePolicy? WindowPolicy
            => Window is null ? null : policies.GetValueOrDefault(Window.PolicyVersion);

        public FreePracticeRules.ConsumeResult Take(DateTimeOffset at, string skill, string mode = "")
        {
            var result = FreePracticeRules.Consume(Window, WindowPolicy, Current, at, skill, mode, Zone, Paid);
            if (result.Kind == FreePracticeConsumeKind.Granted)
            {
                Window = result.State;
                Ledger.Add((skill, result.Units, at));
            }
            return result;
        }

        public bool Ok(DateTimeOffset at, string skill, string mode = "") => Take(at, skill, mode).Kind == FreePracticeConsumeKind.Granted;
    }

    public static IReadOnlyList<FreePracticeCheckRow> RunRules()
    {
        var rows = new List<FreePracticeCheckRow>();
        void Add(string id, string scenario, bool passed, string detail)
            => rows.Add(new FreePracticeCheckRow(id, scenario, passed, detail));

        // W01 - a fresh six-unit window: six Listening then the seventh is denied; three Letters then the fourth is denied.
        {
            var listening = new Sim();
            var six = Enumerable.Range(0, 6).Count(i => listening.Ok(Utc(15, 9, i), L));
            var seventh = listening.Take(Utc(15, 9, 30), L);
            var letters = new Sim();
            var three = Enumerable.Range(0, 3).Count(i => letters.Ok(Utc(15, 9, i), W));
            var fourth = letters.Take(Utc(15, 9, 30), W);
            Add("W01", "A fresh six-unit window: six Listening, the seventh is denied; three Letters, the fourth is denied",
                six == 6 && seventh.Kind == FreePracticeConsumeKind.Exhausted && three == 3 && fourth.Kind == FreePracticeConsumeKind.Exhausted,
                $"{six} Listening granted, 7th {seventh.Kind}; {three} Letters granted, 4th {fourth.Kind}.");
        }

        // W02 - mixed uses cost 1/1/2/2 exactly; the window holds six charged units, not six attempt rows.
        {
            var a = new Sim();
            a.Ok(Utc(15, 9, 0), L); a.Ok(Utc(15, 9, 1), R); a.Ok(Utc(15, 9, 2), W); a.Ok(Utc(15, 9, 3), S, "practice");
            var more = a.Take(Utc(15, 9, 4), L);
            var rowsAndUnits = a.Ledger.Count == 4 && a.Ledger.Sum(x => x.Units) == 6 && a.Window is { Used: 6 };

            var b = new Sim();
            foreach (var skill in new[] { R, R, R, L, L }) b.Ok(Utc(15, 9, 0), skill);
            var letter = b.Take(Utc(15, 9, 5), W);
            var card = b.Take(Utc(15, 9, 6), S, "practice");
            var listening = b.Take(Utc(15, 9, 7), L);

            var c = new Sim();
            foreach (var skill in new[] { R, R, S, W }) c.Ok(Utc(15, 9, 0), skill, skill == S ? "practice" : "");
            var after = c.Take(Utc(15, 9, 8), R);

            Add("W02", "Mixed uses cost 1/1/2/2 exactly: six charged units, not six attempt rows",
                rowsAndUnits && more.Kind == FreePracticeConsumeKind.Exhausted
                && letter.Kind == FreePracticeConsumeKind.Insufficient && card.Kind == FreePracticeConsumeKind.Insufficient
                && listening.Kind == FreePracticeConsumeKind.Granted
                && c.Window is { Used: 6 } && after.Kind == FreePracticeConsumeKind.Exhausted,
                $"L+R+W+S = {a.Ledger.Sum(x => x.Units)} units in {a.Ledger.Count} rows; 3R+2L = 5 units leaves Letter {letter.Kind}, Card {card.Kind}, Listening {listening.Kind}; 2R+S+W = 6 units then {after.Kind}.");
        }

        // W02b - the owner's trial: 3 Reading + 2 Listening + 1 Writing + 1 Speaking is 9 units and cannot all fit one six-unit window.
        {
            var trial = new Sim();
            var order = new[] { (R, ""), (R, ""), (R, ""), (L, ""), (L, ""), (W, ""), (S, "practice") };
            var granted = order.Select((x, i) => trial.Take(Utc(15, 9, i), x.Item1, x.Item2)).ToList();
            var charged = trial.Ledger.Sum(x => x.Units);
            Add("W02b", "The owner's trial (3 Reading + 2 Listening + 1 Writing + 1 Speaking = 9 units) is not all charged to one six-unit window",
                charged <= 6 && granted.Count(g => g.Kind == FreePracticeConsumeKind.Granted) == 5
                && granted[5].Kind == FreePracticeConsumeKind.Insufficient && granted[6].Kind == FreePracticeConsumeKind.Insufficient,
                $"{charged} of 9 units charged; Writing {granted[5].Kind}, Speaking {granted[6].Kind}.");
        }

        // W03 / W05 - one unit left: a two-unit Letter or Card is refused WHOLE (the last unit is kept, nothing is split with a paid wallet)
        // and is not reported as an exhausted window; a one-unit activity can still start.
        {
            var sim = new Sim();
            foreach (var skill in new[] { R, R, R, L, L }) sim.Ok(Utc(15, 9, 0), skill);
            var before = sim.Window;
            var letter = sim.Take(Utc(15, 9, 30), W);
            var untouched = ReferenceEquals(sim.Window, before);
            var windowEnd = Utc(15, 9, 0) + Span;
            var listening = sim.Take(Utc(15, 9, 40), L);
            Add("W03", "At one unit remaining a two-unit Letter or Card is refused without consuming the last unit, and a one-unit activity still starts",
                letter.Kind == FreePracticeConsumeKind.Insufficient && letter.Units == 2 && letter.Remaining == 1 && untouched
                && letter.ReturnAt == windowEnd && listening.Kind == FreePracticeConsumeKind.Granted,
                $"Letter {letter.Kind} (needs {letter.Units}, {letter.Remaining} left), window untouched: {untouched}; normal window end {letter.ReturnAt:O}; Listening {listening.Kind}.");
            Add("W05", "A Letter or Card that does not fit is never split across the free pool and a paid wallet: the pool is left exactly as it was",
                letter.Kind == FreePracticeConsumeKind.Insufficient && untouched && letter.State == before,
                "The whole cost must fit or nothing is spent; the paid fallback is applied by the start gates, never half-funded.");
        }

        // W04 - one Card costs 2; a two-card exam reserves 4 at Card A so Card B can never be refused mid-session.
        {
            var card = Six.Cost(S, "practice");
            var exam = Six.Cost(S, "exam");
            var fresh = new Sim();
            var takenExam = fresh.Take(Utc(15, 9, 0), S, "exam");
            var leftAfterExam = takenExam.Remaining;
            var short3 = new Sim();
            foreach (var _ in new[] { 0, 1, 2 }) short3.Ok(Utc(15, 9, 0), L);
            var examShort = short3.Take(Utc(15, 9, 10), S, "exam");
            Add("W04", "One Speaking Card costs 2; a two-card exam reserves 4 up front, and is refused whole when fewer than 4 remain",
                card == 2 && exam == 4 && takenExam.Kind == FreePracticeConsumeKind.Granted && leftAfterExam == 2
                && examShort.Kind == FreePracticeConsumeKind.Insufficient && short3.Window is { Used: 3 },
                $"Card {card}, exam {exam}; after an exam {leftAfterExam} left; with 3 used the exam is {examShort.Kind} and the window still holds {short3.Window?.Used}.");
        }

        // W06 - compensation gives back exactly what was charged; never twice, never below zero, never from an older window.
        {
            var sim = new Sim();
            sim.Ok(Utc(15, 9, 0), L);
            var exam = sim.Take(Utc(15, 9, 10), S, "exam");
            var window = sim.Window!;
            var back = FreePracticeRules.GiveBack(window, Six, Utc(15, 9, 10), exam.Units);
            var twice = FreePracticeRules.GiveBack(back, Six, Utc(15, 9, 10), exam.Units);
            var older = FreePracticeRules.GiveBack(window, Six, Utc(14, 9, 0), exam.Units);

            var full = new Sim();
            for (var i = 0; i < 6; i++) full.Ok(Utc(15, 9, i), L);
            var exhausted = full.Window is { CooldownUntil: not null };
            var lifted = FreePracticeRules.GiveBack(full.Window!, Six, Utc(15, 9, 5), 1);
            Add("W06", "A failed start gives back exactly the units it was charged: never twice, never below zero, never from an older window",
                exam.Units == 4 && window.Used == 5 && back.Used == 1 && twice.Used == 0 && older.Used == 5
                && exhausted && lifted is { Used: 5, CooldownUntil: null },
                $"exam charged {exam.Units}; {window.Used} -> {back.Used}; asked twice {twice.Used}; older window {older.Used}; exhausted window lifts its cooldown: {lifted.CooldownUntil is null}.");
        }

        // W07 / W08 / W09 - the dedicated limit state: copy, true return time, partial message, no promotional numbers.
        {
            var now = Utc(15, 14, 0);
            var returnAt = now + TimeSpan.FromMinutes(192);
            var error = FreePracticeLimit.Create(returnAt, now);
            var text = error.Message;
            var utcReturn = returnAt.UtcDateTime;
            var copy = text.StartsWith("Keep your momentum going. You've used today's free practice allowance. Your free practice will be available again on ", StringComparison.Ordinal)
                && text.EndsWith($" at {utcReturn.ToString("HH:mm", CultureInfo.InvariantCulture)} (UTC).", StringComparison.Ordinal)
                && FreePracticeLimit.Title == "Keep your momentum going"
                && !text.Contains("Subscription required", StringComparison.OrdinalIgnoreCase);
            var shape = error.StatusCode == StatusCodes.Status402PaymentRequired
                && error.ErrorCode == FreePracticeLimit.ErrorCode
                && error.FieldErrors.Any(f => f.Field == "returnAt")
                && error.FieldErrors.Any(f => f.Field == "serverNow")
                && error.FieldErrors.Any(f => f.Field == "partial" && f.Message == "false");
            Add("W07", "After the last unit the refusal is the dedicated 'Keep your momentum going' state with the true return date and time on the learner's own clock, never 'Subscription required'",
                copy && shape, text);

            var cases = new (int Seconds, string Expected)[]
            {
                (1, "00:00:01"), (59, "00:00:59"), (3600, "01:00:00"), (11_520, "03:12:00"), (86_399, "23:59:59"),
                (86_400, "1 day 00:00:00"), (90_000, "1 day 01:00:00"), (172_800, "2 days 00:00:00"), (604_799, "6 days 23:59:59"),
            };
            var wrong = cases.Where(c => FreePracticeLimit.Countdown(TimeSpan.FromSeconds(c.Seconds)) != c.Expected).ToList();
            var rounding = FreePracticeLimit.Countdown(TimeSpan.FromMilliseconds(500)) == "00:00:01"
                && FreePracticeLimit.Countdown(TimeSpan.FromSeconds(-5)) == "00:00:00";
            Add("W07b", "The live countdown is HH:MM:SS under a day and 'N days HH:MM:SS' from a day up (a week reads '6 days 23:59:59', never '167:59:59'), rounds up to the second and never goes negative",
                wrong.Count == 0 && rounding, wrong.Count == 0 ? "All countdowns match." : $"Wrong for {string.Join(", ", wrong.Select(w => w.Seconds))} seconds.");

            var partial = FreePracticeLimit.Create(returnAt, now, partial: true);
            var partialText = partial.Message;
            var partialOk = partialText.StartsWith("Keep your momentum going. This activity needs more free practice than is left for today", StringComparison.Ordinal)
                && partialText.Contains("shorter activity", StringComparison.Ordinal)
                && !partialText.Contains("used today's free practice allowance", StringComparison.Ordinal)
                && !partialText.Contains("Subscription required", StringComparison.OrdinalIgnoreCase)
                && partial.FieldErrors.Any(f => f.Field == "partial" && f.Message == "true");
            Add("W08", "One unit left and a two-unit activity: a truthful 'not enough for this activity' message that does not claim all free practice is used up",
                partialOk, partialText);

            string[] forbidden = ["credit", "unit", "quota", "token", "remaining", "balance", "consumed", "trial"];
            var leaked = forbidden.Where(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)
                || partialText.Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();
            Add("W09", "No promotional number, balance, cost or consumption wording appears in either candidate message",
                leaked.Count == 0, leaked.Count == 0 ? "Neither message names credits, units, a balance, a quota or a count." : $"Found: {string.Join(", ", leaked)}.");
        }

        // W10 - an eight-attempt window already open at deployment finishes under its own rule; the next window uses six weighted units.
        {
            var sim = new Sim();
            sim.Window = new FreePracticeWindowState(Utc(15, 9, 0), 5, null, null, 1);
            var letter = sim.Take(Utc(15, 10, 0), W);
            var legacyCharge = letter.Units == 1 && sim.Window is { Used: 6, PolicyVersion: 1 };
            sim.Take(Utc(15, 10, 30), L);
            var last = sim.Take(Utc(15, 11, 0), S, "practice");
            var blocked = sim.Take(Utc(16, 8, 59, 59), L);
            var fresh = sim.Take(Utc(16, 9, 0), W);
            Add("W10", "A window already open under the launch rule (8 attempts) finishes under it with no retroactive debit; the next window uses six weighted units",
                legacyCharge && last.Kind == FreePracticeConsumeKind.Granted && sim.Ledger.Count == 4
                && blocked.Kind == FreePracticeConsumeKind.Exhausted
                && fresh.Kind == FreePracticeConsumeKind.Granted && fresh.Units == 2 && sim.Window is { PolicyVersion: 2, Used: 2 },
                $"legacy Letter cost {letter.Units}; cooldown holds until the window's own end, first use + 24 h ({blocked.Kind} at 08:59:59); new window under v{sim.Window?.PolicyVersion}, Letter {fresh.Units} units.");
        }

        // W11 - an edited allowance applies to NEW windows; a window already open keeps the policy it started under.
        {
            var sim = new Sim();
            for (var i = 0; i < 4; i++) sim.Ok(Utc(15, 9, i), L);
            sim.Adopt(FreePracticePolicy.Weighted(3, 3, Span));
            var openWindow = sim.Take(Utc(15, 10, 0), W);
            var keepsOld = openWindow.Kind == FreePracticeConsumeKind.Granted && sim.Window is { PolicyVersion: 2, Used: 6 };
            var next = new[] { 0, 1, 2 }.Count(i => sim.Ok(Utc(16, 10, 1 + i), L));
            var fourth = sim.Take(Utc(16, 10, 30), L);
            Add("W11", "A policy edit (6 -> 3) applies to new windows only: the open window keeps six, nobody is revoked, the next window holds three",
                keepsOld && next == 3 && fourth.Kind == FreePracticeConsumeKind.Exhausted && sim.Window is { PolicyVersion: 3 },
                $"open window finished under v2 ({sim.Ledger.Count(x => x.At < Utc(16, 0, 0))} rows); new window under v{sim.Window?.PolicyVersion}: {next} granted, 4th {fourth.Kind}.");
        }

        // W12 - the ledger reconciles with the window: weighted units, not attempt rows.
        {
            var sim = new Sim();
            sim.Ok(Utc(15, 9, 0), R); sim.Ok(Utc(15, 9, 1), W); sim.Ok(Utc(15, 9, 2), L); sim.Ok(Utc(15, 9, 3), L);
            var units = sim.Ledger.Sum(x => x.Units);
            Add("W12", "The ledger's credited cost per attempt adds up to the window's units",
                sim.Window is { } w && w.Used == units && units == 5 && sim.Ledger.Count == 4,
                $"{sim.Ledger.Count} ledger rows charge {units} units; the window holds {sim.Window?.Used}.");
        }

        // 05 / 05b / 06 / 14a - the timing rules of the 10 Nov brief, in weighted units (six Listening activities fill the pool).
        {
            var account = new Sim();
            foreach (var at in new[] { Utc(15, 9, 7), Utc(15, 10, 0), Utc(15, 11, 0), Utc(15, 12, 0), Utc(15, 12, 30) }) account.Ok(at, L);
            var sixth = account.Take(Utc(15, 13, 27, 0), L);
            var beforeOk = account.Take(Utc(16, 9, 6, 59), L);
            var atRefresh = account.Take(Utc(16, 9, 0), L);
            var atOk = account.Take(Utc(16, 9, 7, 0), L);
            Add("05", "The sixth unit at 13:27:00 -> free practice returns 24 h after the learner's first use (09:07 next day), never at a fixed 09:00 reset",
                sixth.Kind == FreePracticeConsumeKind.Granted && beforeOk.ReturnAt == Utc(16, 9, 7, 0)
                && beforeOk.Kind == FreePracticeConsumeKind.Exhausted && atRefresh.Kind == FreePracticeConsumeKind.Exhausted
                && atOk.Kind == FreePracticeConsumeKind.Granted,
                $"blocked until {beforeOk.ReturnAt:O}; 09:06:59 {beforeOk.Kind}; 09:00 still {atRefresh.Kind}; 09:07:00 {atOk.Kind}.");
        }

        {
            var account = new Sim();
            for (var i = 0; i < 5; i++) account.Ok(Utc(15, 20, i), L);
            account.Ok(Utc(15, 23, 58), L);
            var midnight = account.Take(Utc(16, 0, 0), L);
            var noon = account.Take(Utc(16, 12, 0), L);
            var returned = account.Take(Utc(16, 20, 0), L);
            Add("05b", "No midnight reset: a window that began at 20:00 returns at 20:00 the next day, not at midnight",
                midnight.Kind == FreePracticeConsumeKind.Exhausted && noon.ReturnAt == Utc(16, 20, 0) && returned.Kind == FreePracticeConsumeKind.Granted,
                $"00:00 {midnight.Kind}; returns at {noon.ReturnAt:O}.");
        }

        {
            var account = new Sim();
            account.Ok(Utc(15, 9, 0), L); account.Ok(Utc(15, 9, 30), L); account.Ok(Utc(15, 10, 0), L); account.Ok(Utc(15, 11, 0), L);
            var stillSame = account.Ok(Utc(16, 8, 59), L) && account.Window is { Used: 5 } same && same.StartedAt == Utc(15, 9, 0);
            var refreshed = account.Ok(Utc(16, 9, 0), L) && account.Window is { Used: 1 } fresh && fresh.StartedAt == Utc(16, 9, 0);
            Add("06", "A partly used 24 h window refreshes 24 h after its first debit",
                stillSame && refreshed, $"08:59 keeps the window (5 units); 09:00 opens a fresh window ({account.Window?.Used} unit).");
        }

        {
            var account = new Sim();
            for (var i = 0; i < 3; i++) account.Ok(Utc(15, 9, i), L);
            account.Ok(Utc(15, 20, 0), L);
            Add("14a", "No top-up before the window ends (login, refresh and restart never touch the rule)",
                account.Window is { Used: 4 } w && w.StartedAt == Utc(15, 9, 0), $"{account.Window?.Used} units, window opened {account.Window?.StartedAt:O}.");
        }

        // Defensive rule: a window already at its allowance blocks until it refreshes, even without a stored cooldown.
        {
            var window = new FreePracticeWindowState(Utc(15, 9, 0), 6, null, null, 2);
            var view = FreePracticeRules.Evaluate(window, Six, Six, Utc(15, 12, 0));
            Add("04c", "A window already at its allowance blocks until it refreshes, even without a stored cooldown",
                view.BlockedUntil == Utc(16, 9, 0), $"blocked until {view.BlockedUntil:O}.");
        }

        // 01 / 11 / 12 / 13 - the 10 Nov wave examples (the original switch's two modes still behave exactly as before).
        {
            var wave1 = Utc(15, 9, 0);
            var wave2 = Utc(21, 9, 0);
            var wave3 = Utc(25, 9, 0);
            var a = Utc(1, 8, 0);
            var b = Utc(2, 8, 0);
            var c = Utc(15, 10, 0);
            var d = Utc(19, 9, 0);
            var e = Utc(21, 10, 0);
            var f = Utc(25, 9, 30);
            bool In(string mode, DateTimeOffset on, DateTimeOffset created) => FreePracticeRules.InAudience(mode, on, created);

            Add("01", "First ON (wave 1): every existing account and anyone who signs up while it is ON qualifies",
                In(FreePracticeAudience.FirstAll, wave1, a) && In(FreePracticeAudience.FirstAll, wave1, b) && In(FreePracticeAudience.FirstAll, wave1, c),
                "A, B (existing) and C (new) are covered by wave 1.");
            Add("11", "A later new-accounts-only wave never re-grants an older account",
                !In(FreePracticeAudience.LaterNewOnly, wave2, a) && !In(FreePracticeAudience.LaterNewOnly, wave2, b) && !In(FreePracticeAudience.LaterNewOnly, wave2, c),
                "A, B, C are not covered by a later wave.");
            Add("12", "An account registered while no campaign was active does not qualify at the next new-accounts-only wave",
                !In(FreePracticeAudience.LaterNewOnly, wave2, d), "D (registered in the gap) is not covered.");
            Add("13", "Only accounts registered after a later activation qualify for that wave",
                In(FreePracticeAudience.LaterNewOnly, wave2, e) && !In(FreePracticeAudience.LaterNewOnly, wave3, e) && In(FreePracticeAudience.LaterNewOnly, wave3, f),
                "E is covered by wave 2 only; F by wave 3 only.");
        }

        // AUD-01..AUD-03 - the three audience choices, exactly.
        var activation = Utc(15, 9, 0);
        var oldAccount = Utc(1, 8, 0);
        var newAccount = Utc(15, 10, 0);
        {
            bool In(string mode, DateTimeOffset created) => FreePracticeRules.InAudience(mode, activation, created);
            Add("AUD-01", "New registrations only: an old account is excluded; a newly registered account qualifies after activation",
                !In(FreePracticeAudience.NewOnly, oldAccount) && In(FreePracticeAudience.NewOnly, newAccount) && In(FreePracticeAudience.NewOnly, activation),
                "Created before the activation time: excluded. Created at or after it: covered.");
            Add("AUD-02", "Existing learners only: an old account qualifies; registration after launch does not",
                In(FreePracticeAudience.ExistingOnly, oldAccount) && !In(FreePracticeAudience.ExistingOnly, newAccount) && !In(FreePracticeAudience.ExistingOnly, activation),
                "Created before the activation time: covered. At or after it: never joins.");
            Add("AUD-03", "Both: old and new accounts qualify (staff and anonymous visitors never do: the gate loads learner accounts only)",
                In(FreePracticeAudience.Both, oldAccount) && In(FreePracticeAudience.Both, newAccount),
                "Existing at launch and registered later are both covered.");
        }

        // AUD-04 - pause and resume keep the same audience, usage and windows, and mint nothing.
        {
            var sim = new Sim();
            for (var i = 0; i < 3; i++) sim.Ok(Utc(15, 9, i), L);
            var windowBefore = sim.Window;
            var at = Utc(15, 12, 0);
            var viewBefore = FreePracticeRules.Evaluate(windowBefore, Six, Six, at);
            var paused = FreePracticeRules.Transition(FreePracticeStates.Active, "pause");
            var resumed = FreePracticeRules.Transition(paused ?? "", "resume");
            var viewAfter = FreePracticeRules.Evaluate(sim.Window, Six, Six, at);
            var cannotRestart = FreePracticeRules.Transition(FreePracticeStates.Paused, "activate") is null;
            Add("AUD-04", "Pause and Resume keep exactly the same audience, usage and 24-hour windows; resume cannot open a new wave or mint credits",
                paused == FreePracticeStates.Paused && resumed == FreePracticeStates.Active && viewBefore == viewAfter && windowBefore == sim.Window && cannotRestart,
                $"active -> {paused} -> {resumed}; the window and what it allows are unchanged ({windowBefore?.Used} units); a paused campaign cannot be activated again.");
        }

        // AUD-05 - a genuinely new campaign may target former beneficiaries: audience is derived from registration time only.
        {
            var secondActivation = Utc(25, 9, 0);
            var covered = FreePracticeRules.InAudience(FreePracticeAudience.ExistingOnly, secondActivation, oldAccount)
                && FreePracticeRules.InAudience(FreePracticeAudience.Both, secondActivation, oldAccount);
            Add("AUD-05", "A genuinely NEW campaign may target former beneficiaries when the owner chooses Existing or Both",
                covered, "Eligibility has no history input: an account that used an earlier campaign is covered again by a new campaign that includes existing learners.");
        }

        // AUD-06 - Black Friday wave 1 is untouched: its stored value (FIRST_ALL) means exactly what Both means, and later-only means new-only.
        {
            var same = new[] { oldAccount, newAccount, activation }.All(created =>
                FreePracticeRules.InAudience(FreePracticeAudience.FirstAll, activation, created) == FreePracticeRules.InAudience(FreePracticeAudience.Both, activation, created)
                && FreePracticeRules.InAudience(FreePracticeAudience.LaterNewOnly, activation, created) == FreePracticeRules.InAudience(FreePracticeAudience.NewOnly, activation, created));
            Add("AUD-06", "Black Friday wave 1 stays intact: its stored audience (FIRST_ALL) is read exactly as Both and the weighted change touches no cohort",
                same, "The migration keeps the wave, its cohort, ledger and windows; only new windows adopt the new policy (see W10 and the live audits D01-D08).");
        }

        // AUD-07 - every audience works with six weighted units.
        {
            var all = new[] { FreePracticeAudience.NewOnly, FreePracticeAudience.ExistingOnly, FreePracticeAudience.Both };
            var ok = all.All(mode =>
            {
                var created = mode == FreePracticeAudience.ExistingOnly ? oldAccount : newAccount;
                if (!FreePracticeRules.InAudience(mode, activation, created)) return false;
                var sim = new Sim();
                return sim.Ok(Utc(15, 9, 0), L) && sim.Ok(Utc(15, 9, 1), R) && sim.Ok(Utc(15, 9, 2), W)
                    && sim.Ok(Utc(15, 9, 3), S, "practice") && sim.Window is { Used: 6 } && !sim.Ok(Utc(15, 9, 4), L);
            });
            Add("AUD-07", "Every audience works with six weighted units (Listening/Reading 1; Letter/Card 2)",
                ok, "New only, Existing only and Both each fund Listening + Reading + Letter + Card = 6 units and then stop.");
        }

        // AUD-08 - the state machine: End is final, nothing skips activation, nothing is minted by a state change.
        {
            string[] actions = ["schedule", "unschedule", "activate", "pause", "resume", "end"];
            var endedFinal = actions.All(a => FreePracticeRules.Transition(FreePracticeStates.Ended, a) is null);
            var noSkips = FreePracticeRules.Transition(FreePracticeStates.Draft, "pause") is null
                && FreePracticeRules.Transition(FreePracticeStates.Draft, "resume") is null
                && FreePracticeRules.Transition(FreePracticeStates.Active, "activate") is null
                && FreePracticeRules.Transition(FreePracticeStates.Scheduled, "pause") is null;
            Add("AUD-08", "End is final and no state change can skip activation",
                endedFinal && noSkips,
                "Preview + confirmation, system-administrator-only writes, the immutable audit rows and 'no notification is sent' are enforced by the endpoints and service (see docs); they are not simulated here.");
        }

        // FS-01 - Final UI and Logic Updates (11 Nov 2026): no separate Free Mock Sample entitlement beside the campaign. The decision the
        // sample gates take (FreePracticeCoverage.Decide) covers exactly the learner accounts an ACTIVE campaign reaches.
        {
            var asOf = Utc(15, 12, 0);
            FreePracticeCampaign Campaign(string state, DateTimeOffset? end = null, bool enabledMirror = false) => new()
            {
                Id = "fpc-selfcheck",
                State = state,
                Enabled = enabledMirror,
                CurrentActivationId = "fpw-selfcheck",
                ScheduledEndAt = end,
            };
            bool Covers(FreePracticeCampaign? campaign, string audience, string role, DateTimeOffset? created)
                => FreePracticeCoverage.Decide(campaign, audience, activation, role, created, asOf);

            var learner = ApplicationUserRoles.Learner;
            var active = Campaign(FreePracticeStates.Active, enabledMirror: true);
            var activeBoth = Covers(active, FreePracticeAudience.Both, learner, oldAccount) && Covers(active, FreePracticeAudience.Both, learner, newAccount);
            var audiences = !Covers(active, FreePracticeAudience.NewOnly, learner, oldAccount) && Covers(active, FreePracticeAudience.NewOnly, learner, newAccount)
                && Covers(active, FreePracticeAudience.ExistingOnly, learner, oldAccount) && !Covers(active, FreePracticeAudience.ExistingOnly, learner, newAccount);
            var notOpen = new[]
            {
                Campaign(FreePracticeStates.Draft), Campaign(FreePracticeStates.Scheduled), Campaign(FreePracticeStates.Paused),
                Campaign(FreePracticeStates.Paused, enabledMirror: true), Campaign(FreePracticeStates.Ended),
            }.All(c => !Covers(c, FreePracticeAudience.Both, learner, newAccount));
            var pastEnd = !Covers(Campaign(FreePracticeStates.Active, end: asOf.AddMinutes(-1), enabledMirror: true), FreePracticeAudience.Both, learner, newAccount);
            var neverStaff = !Covers(active, FreePracticeAudience.Both, ApplicationUserRoles.Admin, newAccount)
                && !Covers(active, FreePracticeAudience.Both, learner, null) && !Covers(null, FreePracticeAudience.Both, learner, newAccount);
            Add("FS-01", "A Free Mock Sample is not a separate entitlement while a campaign covers the account: only an ACTIVE campaign covers a learner inside its audience",
                activeBoth && audiences && notOpen && pastEnd && neverStaff,
                "Active covers Both (old + new), New-only (new) and Existing-only (old); draft, scheduled, paused, ended and past-end campaigns, staff, an unknown account and no campaign do not (the sample is offered again then).");
        }

        // FS-02 - a sample on a covered account is an ordinary practice item: its normal weighted units from the ONE pool, never extra free access.
        {
            var sim = new Sim();
            var sampleItems = new (string Skill, string Mode)[] { (W, ""), (S, "practice"), (L, ""), (R, "") };
            var granted = sampleItems.Select((x, i) => sim.Take(Utc(15, 9, i), x.Skill, x.Mode)).ToList();
            var charged = sim.Ledger.Sum(x => x.Units);
            var another = sim.Take(Utc(15, 9, 30), W);
            var anotherSpeaking = sim.Take(Utc(15, 9, 31), S, "practice");
            Add("FS-02", "A free sample on a covered account spends its normal weighted units (Writing 2, Speaking 2, Listening 1, Reading 1) from the one pool and creates no extra free usage",
                granted.All(g => g.Kind == FreePracticeConsumeKind.Granted) && charged == 6 && sim.Window is { Used: 6 }
                && another.Kind == FreePracticeConsumeKind.Exhausted && anotherSpeaking.Kind == FreePracticeConsumeKind.Exhausted,
                $"{granted.Count(g => g.Kind == FreePracticeConsumeKind.Granted)} sample items charged {charged} units; a further sample Letter is {another.Kind} and a further sample Card is {anotherSpeaking.Kind}.");
        }

        // FS-03 - the live switch behind FS-01/FS-02 is in the owner's position (on): a covered account has no free entitlement beside the pool.
        {
            var inside = TunableConfig.Tunables.FreePracticeSamplesInsidePool.Value;
            Add("FS-03", "The admin switch 'Free Mock Samples count inside the campaign pool' is ON (the owner's rule of 11 Nov 2026)",
                inside,
                inside
                    ? "On: while a campaign covers an account its Free Mock Samples, free-sample papers and free-tier window grant nothing beside the pool."
                    : "OFF in Admin > Settings > All backend tunables (free_practice.samples_inside_pool): covered accounts currently keep their separate free entitlements as well as the pool.");
        }


        // P01 / P02 / P03 / P04 / C01 / C02 / X01 - the owner's requirements of 5 Dec 2026: day / week / month windows, separate cohorts,
        // the learner's own clock, copy that follows the window, and the per-account block. Every example is the PDF's own.
        {
            // A Tuesday first use: the allowance is spent across the week and returns the FOLLOWING Tuesday, not seven days after it was used up.
            var weekly = new FreePracticePolicy(5, 6, TimeSpan.FromHours(168), 1, 1, 2, 2, 4, FreePracticePeriod.Week);
            var sim = new Sim();
            sim.Adopt(weekly);
            var spread = sim.Ok(Utc(3, 9, 0), L) && sim.Ok(Utc(4, 9, 0), L) && sim.Ok(Utc(5, 9, 0), L)
                && sim.Ok(Utc(6, 9, 0), W) && sim.Ok(Utc(7, 9, 0), L) && sim.Window is { Used: 6 };
            var saturday = sim.Take(Utc(7, 9, 30), L);
            var mondayNight = sim.Take(Utc(9, 23, 59), L);
            var tuesdayEarly = sim.Take(Utc(10, 8, 59, 59), L);
            var tuesday = sim.Take(Utc(10, 9, 0), L);
            Add("P01", "A weekly policy lets a learner spend the allowance across the 7 days, then returns the following Tuesday (not 7 days after the last use)",
                spread && saturday.ReturnAt == Utc(10, 9, 0) && mondayNight.Kind == FreePracticeConsumeKind.Exhausted
                && tuesdayEarly.Kind == FreePracticeConsumeKind.Exhausted && tuesday.Kind == FreePracticeConsumeKind.Granted
                && sim.Window is { Used: 1 } fresh && fresh.StartedAt == Utc(10, 9, 0),
                $"first use Tue 3 Nov 09:00, six units spent by Sat 7 Nov; blocked until {saturday.ReturnAt:O}; Mon 23:59 {mondayNight.Kind}; Tue 09:00 {tuesday.Kind}.");
        }

        {
            // A monthly policy: first use 12 Oct returns 12 Nov even when the allowance was used up earlier (20 Oct); 31 Jan clamps to the last day.
            var monthly = new FreePracticePolicy(6, 3, TimeSpan.FromHours(720), 1, 1, 2, 2, 4, FreePracticePeriod.Month);
            var oct12 = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
            var sim = new Sim();
            sim.Adopt(monthly);
            var spent = sim.Ok(oct12, L) && sim.Ok(oct12.AddDays(3), L) && sim.Ok(oct12.AddDays(8), L) && sim.Window is { Used: 3 };
            var blocked = sim.Take(oct12.AddDays(20), L);
            var nov11 = sim.Take(new DateTimeOffset(2026, 11, 11, 23, 59, 0, TimeSpan.Zero), L);
            var nov12 = sim.Take(new DateTimeOffset(2026, 11, 12, 9, 0, 0, TimeSpan.Zero), L);
            var clamp = FreePracticeRules.WindowEnd(new DateTimeOffset(2027, 1, 31, 10, 0, 0, TimeSpan.Zero), FreePracticePeriod.Month, monthly.Span, null)
                == new DateTimeOffset(2027, 2, 28, 10, 0, 0, TimeSpan.Zero);
            Add("P02", "A monthly policy: first use on 12 Oct can use again from 12 Nov, wherever in the month the allowance was used up",
                spent && blocked.ReturnAt == new DateTimeOffset(2026, 11, 12, 9, 0, 0, TimeSpan.Zero)
                && nov11.Kind == FreePracticeConsumeKind.Exhausted && nov12.Kind == FreePracticeConsumeKind.Granted && clamp,
                $"used up on 20 Oct, blocked until {blocked.ReturnAt:O}; 11 Nov 23:59 {nov11.Kind}; 12 Nov 09:00 {nov12.Kind}; 31 Jan clamps to 28 Feb: {clamp}.");
        }

        {
            // The live campaign's policy was written before the day/week/month periods existed: six units in a 168-hour fixed-length window.
            // The owner's rule of 7 Dec 2026 is that the window starts at the learner's first use and is never pushed, so the return time is
            // first use + 168 h even when the sixth unit is spent minutes later. The earlier rule returned last debit + 168 h instead, which
            // pushed the promise by however long the learner took to spend the window (3m54s on the account that reported it).
            var legacyWeek = new FreePracticePolicy(3, 6, TimeSpan.FromHours(168), 1, 1, 2, 2, 4);
            var sim = new Sim();
            sim.Adopt(legacyWeek);
            var firstUse = Utc(6, 0, 25, 57);
            var spent = Enumerable.Range(0, 5).All(i => sim.Ok(firstUse.AddSeconds(i * 50), L));
            var last = sim.Take(firstUse.AddMinutes(3).AddSeconds(54), L);
            var after = sim.Take(firstUse.AddMinutes(4).AddSeconds(30), L);
            var expected = firstUse.AddHours(168);
            var cooldown = sim.Window?.CooldownUntil;
            Add("P05", "A fixed-length (hours) policy returns at the end of the window that started at first use, never 168 h after the last debit",
                spent && last.Kind == FreePracticeConsumeKind.Granted && sim.Window is { Used: 6 }
                && cooldown == expected && after.Kind == FreePracticeConsumeKind.Exhausted && after.ReturnAt == expected,
                $"first use {firstUse:O}, last unit {firstUse.AddMinutes(3).AddSeconds(54):O}; cooldown {cooldown:O} (expected {expected:O}); next start {after.Kind} until {after.ReturnAt:O}.");
        }

        {
            // A refused attempt is a read-only answer: it never moves the window, its start or its return time, and the next refusal says the
            // same time (owner bug report of 7 Dec 2026: the promise drifted to the moment of the refused attempt).
            var weekly = new FreePracticePolicy(3, 6, TimeSpan.FromHours(168), 1, 1, 2, 2, 4, FreePracticePeriod.Week);
            var sim = new Sim();
            sim.Adopt(weekly);
            var start = Utc(6, 9, 0);
            var spent = Enumerable.Range(0, 6).All(i => sim.Ok(start.AddSeconds(i * 20), L));
            var before = sim.Window;
            var refused = sim.Take(start.AddMinutes(3), L);
            var refusedAgain = sim.Take(start.AddMinutes(7), W);
            var refusedMuchLater = sim.Take(start.AddHours(20), S, "practice");
            Add("P06", "A refused attempt changes nothing: the window, its start and the return time are exactly what the last grant left",
                spent && refused.Kind == FreePracticeConsumeKind.Exhausted && sim.Window == before
                && refused.ReturnAt == start.AddDays(7) && refusedAgain.ReturnAt == start.AddDays(7)
                && refusedMuchLater.ReturnAt == start.AddDays(7),
                $"six units spent from {start:O}; window unchanged after three refusals: {sim.Window == before}; return {refused.ReturnAt:O} / {refusedAgain.ReturnAt:O} / {refusedMuchLater.ReturnAt:O}.");
        }

        {
            // A window stored before 7 Dec 2026 carries a cooldown anchored on the debit that used the allowance up (first use + 3m54s + 168 h).
            // Reading that row must answer the rule's own time, never the stored drift, so no learner waits past their own window because of data the
            // old rule wrote; the 20270327 correction rewrites the stored value to the same time.
            var legacyWeek = new FreePracticePolicy(3, 6, TimeSpan.FromHours(168), 1, 1, 2, 2, 4);
            var firstUse = Utc(6, 0, 25, 57);
            var lastUnit = firstUse.AddMinutes(3).AddSeconds(54);
            var expected = firstUse.AddHours(168);
            var stored = new FreePracticeWindowState(firstUse, 6, lastUnit, lastUnit.AddHours(168), 3);
            var read = FreePracticeRules.Evaluate(stored, legacyWeek, legacyWeek, lastUnit.AddHours(1), null);
            var corrected = FreePracticeRules.CooldownEnd(stored, legacyWeek, null);
            var stillBlocked = FreePracticeRules.Evaluate(stored, legacyWeek, legacyWeek, expected.AddSeconds(-1), null);
            var reopened = FreePracticeRules.Evaluate(stored, legacyWeek, legacyWeek, expected, null);
            Add("P07", "A window stored by the old rule returns at first use + the window length, not 168 h after the last debit",
                read.BlockedUntil == expected && corrected == expected && !stillBlocked.Reset && reopened.Reset,
                $"stored cooldown {stored.CooldownUntil:O} (drifted); read as {read.BlockedUntil:O}; corrected to {corrected:O}; a second before {expected:O} blocked={!stillBlocked.Reset}, at it reopened={reopened.Reset}.");
        }

        {
            // The window is counted on the learner's own calendar: a London learner whose clocks go back mid-week still gets the same wall-clock
            // time on the following Tuesday, and a Cairo learner whose first use falls just after local midnight returns on the same local date.
            var london = FreePracticeZones.Find("Europe/London");
            var cairo = FreePracticeZones.Find("Africa/Cairo");
            var zonesKnown = london.Id == "Europe/London" && cairo.Id == "Africa/Cairo";
            var londonStart = new DateTimeOffset(2026, 10, 19, 23, 30, 0, TimeSpan.Zero); // Tue 20 Oct 00:30 BST
            var londonEnd = FreePracticeRules.WindowEnd(londonStart, FreePracticePeriod.Week, TimeSpan.FromHours(168), london);
            var londonLocal = TimeZoneInfo.ConvertTime(londonEnd, london);
            var cairoStart = new DateTimeOffset(2026, 10, 11, 21, 30, 0, TimeSpan.Zero); // Mon 12 Oct 00:30 Cairo
            var cairoEnd = FreePracticeRules.WindowEnd(cairoStart, FreePracticePeriod.Month, TimeSpan.FromHours(720), cairo);
            var cairoLocal = TimeZoneInfo.ConvertTime(cairoEnd, cairo);
            // The same rule through the gatekeeper's own path (Consume with the learner's zone): a London learner who spends a one-credit week
            // in one go is held until the local return time, not until 168 hours later.
            var londonSim = new Sim { Zone = london };
            londonSim.Adopt(new FreePracticePolicy(7, 1, TimeSpan.FromHours(168), 1, 1, 2, 2, 4, FreePracticePeriod.Week));
            var spentAtOnce = londonSim.Ok(londonStart, L);
            var heldUntil = londonSim.Take(londonStart.AddDays(3), L);
            var throughGate = spentAtOnce && heldUntil.Kind == FreePracticeConsumeKind.Exhausted && heldUntil.ReturnAt == londonEnd;
            var ok = zonesKnown && throughGate
                && londonLocal is { Year: 2026, Month: 10, Day: 27, Hour: 0, Minute: 30 }
                && cairoLocal is { Year: 2026, Month: 11, Day: 12, Hour: 0, Minute: 30 };
            Add("P03", "A day, week or month ends on the learner's own calendar: same local clock time one week or month later, across a clock change",
                ok,
                zonesKnown
                    ? $"London Tue 20 Oct 00:30 -> {londonLocal:ddd d MMM HH:mm}; Cairo 12 Oct 00:30 -> {cairoLocal:ddd d MMM HH:mm}; held through the gatekeeper until {heldUntil.ReturnAt:O}."
                    : "This server has no time zone data for Europe/London or Africa/Cairo, so local times fall back to UTC: install tzdata on the host.");
        }

        {
            var returnAt = Utc(10, 9, 0);
            var now = Utc(3, 9, 0);
            var cairoMsg = FreePracticeLimit.Create(returnAt, now, false, "week", "Africa/Cairo").Message;
            var londonMsg = FreePracticeLimit.Create(new DateTimeOffset(2026, 7, 14, 10, 0, 0, TimeSpan.Zero), now, false, "week", "Europe/London").Message;
            var londonKnown = FreePracticeZones.Find("Europe/London").Id == "Europe/London" && FreePracticeZones.Find("Africa/Cairo").Id == "Africa/Cairo";
            var local = londonKnown
                && cairoMsg.EndsWith("on 10 November 2026 at 11:00 (UTC+02:00).", StringComparison.Ordinal)
                && londonMsg.EndsWith("on 14 July 2026 at 11:00 (UTC+01:00).", StringComparison.Ordinal);
            var day = FreePracticeLimit.Create(returnAt, now, false, "day", null).Message;
            var week = FreePracticeLimit.Create(returnAt, now, false, "week", null).Message;
            var month = FreePracticeLimit.Create(returnAt, now, false, "month", null).Message;
            var weekPartial = FreePracticeLimit.Create(returnAt, now, true, "week", null).Message;
            var monthPartial = FreePracticeLimit.Create(returnAt, now, true, "month", null).Message;
            var words = day.Contains("used today's free practice allowance", StringComparison.Ordinal)
                && week.Contains("used this week's free practice allowance", StringComparison.Ordinal)
                && month.Contains("used this month's free practice allowance", StringComparison.Ordinal)
                && weekPartial.Contains("than is left for this week, but", StringComparison.Ordinal)
                && monthPartial.Contains("than is left for this month, but", StringComparison.Ordinal)
                && !week.Contains("today", StringComparison.Ordinal) && !month.Contains("today", StringComparison.Ordinal);
            Add("P04", "The learner's message follows the window ('today' / 'this week' / 'this month') and states the return time on the learner's own clock, not UTC",
                words && local,
                londonKnown ? $"Cairo: {cairoMsg} | London: {londonMsg}" : "This server has no time zone data for Europe/London or Africa/Cairo, so the return time cannot be shown in local time: install tzdata on the host.");
        }

        {
            // Separate cohorts: one rule puts a learner in exactly one cohort; each cohort uses its own policy at the same time, independently.
            var forNew = new FreePracticePolicy(7, 6, TimeSpan.FromHours(168), 1, 1, 2, 2, 4, FreePracticePeriod.Week, FreePracticeCohort.New);
            var forExisting = new FreePracticePolicy(8, 3, TimeSpan.FromHours(720), 1, 1, 2, 2, 4, FreePracticePeriod.Month, FreePracticeCohort.Existing);
            var all = new[] { FreePracticePolicy.Launch, Six, forNew, forExisting };
            var cohortNew = FreePracticeRules.CohortOf(activation, newAccount);
            var cohortOld = FreePracticeRules.CohortOf(activation, oldAccount);
            var boundary = FreePracticeRules.CohortOf(activation, activation) == FreePracticeCohort.New
                && FreePracticeRules.CohortOf(activation, activation.AddTicks(-1)) == FreePracticeCohort.Existing;

            var newSim = new Sim();
            newSim.Adopt(FreePracticeRules.PolicyForCohort(all, cohortNew)!);
            var existingSim = new Sim();
            existingSim.Adopt(FreePracticeRules.PolicyForCohort(all, cohortOld)!);
            var newGets = Enumerable.Range(0, 6).Count(i => newSim.Ok(Utc(16, 9, i), L));
            var existingGets = Enumerable.Range(0, 3).Count(i => existingSim.Ok(Utc(16, 9, i), L));
            var newStillOpen = newSim.Window is { Used: 6 } && !newSim.Ok(Utc(16, 10, 0), L);
            var existingStopped = !existingSim.Ok(Utc(16, 10, 0), L) && existingSim.Window is { Used: 3 };
            var existingNextMonth = existingSim.Take(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero), L).Kind == FreePracticeConsumeKind.Granted;
            var newNextWeek = newSim.Take(Utc(23, 9, 0), L).Kind == FreePracticeConsumeKind.Granted;
            Add("C01", "Two cohort policies run at once (6 per week for new registrations, 3 per month for existing learners): each learner uses and waits on their own allowance",
                cohortNew == FreePracticeCohort.New && cohortOld == FreePracticeCohort.Existing && boundary
                && newGets == 6 && existingGets == 3 && newStillOpen && existingStopped && existingNextMonth && newNextWeek,
                $"new learner {newGets}/6 then blocked, back after a week: {newNextWeek}; existing learner {existingGets}/3 then blocked, back after a month: {existingNextMonth}; created at the activation instant is New.");

            var fallback = FreePracticeRules.PolicyForCohort(all, FreePracticeCohort.New)?.Version == 7
                && FreePracticeRules.PolicyForCohort(new[] { FreePracticePolicy.Launch, Six }, FreePracticeCohort.New) is null
                && FreePracticeRules.PolicyForCohort(new[] { forNew with { Retired = true }, Six }, FreePracticeCohort.New) is null
                && FreePracticeRules.PolicyForCohort(new[] { forNew, forNew with { Version = 9, Allowance = 4 } }, FreePracticeCohort.New)?.Allowance == 4;
            var reach = FreePracticeRules.CohortsOf(FreePracticeAudience.NewOnly) is [FreePracticeCohort.New]
                && FreePracticeRules.CohortsOf(FreePracticeAudience.ExistingOnly) is [FreePracticeCohort.Existing]
                && FreePracticeRules.CohortsOf(FreePracticeAudience.Both).Count == 2
                && FreePracticeRules.CohortsOf(FreePracticeAudience.FirstAll).Count == 2;
            Add("C02", "A cohort without a policy of its own (or whose policy was removed) uses the campaign default; the newest version of a cohort's policy wins; the audience limits which cohorts exist",
                fallback && reach, "New / Existing resolve to their own newest policy, otherwise to the default; a removed policy is skipped; New-only reaches only New, Existing-only only Existing.");
        }

        {
            // The per-account block: a blocked learner is never covered; lifting it covers them again; nothing else about the rule changes.
            var asOf = Utc(15, 12, 0);
            var campaign = new FreePracticeCampaign
            {
                Id = "fpc-selfcheck", State = FreePracticeStates.Active, Enabled = true, CurrentActivationId = "fpw-selfcheck",
            };
            var learner = ApplicationUserRoles.Learner;
            var before = FreePracticeCoverage.Decide(campaign, FreePracticeAudience.Both, activation, learner, oldAccount, asOf);
            var blocked = FreePracticeCoverage.Decide(campaign, FreePracticeAudience.Both, activation, learner, oldAccount, asOf, excluded: true);
            var lifted = FreePracticeCoverage.Decide(campaign, FreePracticeAudience.Both, activation, learner, oldAccount, asOf, excluded: false);
            Add("X01", "A blocked learner is not covered by the campaign (no free practice, paid access untouched); lifting the block covers them again at once",
                before && !blocked && lifted,
                "Covered -> blocked -> covered again. The block is checked on every start, so it applies at once to new usage; past ledger rows, windows and enrolments are never edited. Sign-in and paid access are not part of the campaign and are never touched.");
        }

        {
            // Paid training (owner requirement of 5 Dec 2026): the acceptance test, run through the real rule.
            var free = new Sim();
            var freeGets = Enumerable.Range(0, 6).Count(i => free.Ok(Utc(15, 9, i), L));

            // An active Ultimate course from the start: no credits, no window opened, no return time promised.
            var ultimate = new Sim { Paid = true };
            var refused = ultimate.Take(Utc(15, 9, 0), L);
            var untouched = refused.Kind == FreePracticeConsumeKind.NotCovered && refused.ReturnAt is null
                && ultimate.Window is null && ultimate.Ledger.Count == 0;

            // Buys during a free window: keeps what is left of it, gets no new window after it.
            var mid = new Sim();
            mid.Ok(Utc(15, 9, 0), L);
            mid.Paid = true;
            var kept = Enumerable.Range(0, 5).Count(i => mid.Ok(Utc(15, 9, 10 + i), L));
            var usedUp = mid.Take(Utc(15, 9, 30), L);
            var afterWindow = mid.Take(Utc(16, 10, 0), L);
            var noNewWindow = mid.Window is { Used: 6 } closed && closed.StartedAt == Utc(15, 9, 0)
                && usedUp.Kind == FreePracticeConsumeKind.NotCovered && usedUp.ReturnAt is null
                && afterWindow.Kind == FreePracticeConsumeKind.NotCovered;

            // The package expires: eligible again from the next window.
            mid.Paid = false;
            var back = mid.Take(Utc(16, 11, 0), L);
            var reopened = back.Kind == FreePracticeConsumeKind.Granted && mid.Window is { Used: 1 } fresh && fresh.StartedAt == Utc(16, 11, 0);

            // One unit left and a two-unit Letter: not covered (no "more than is left" message for a paid learner), the one-unit activity still is.
            var oneLeft = new Sim();
            foreach (var spent in Enumerable.Range(0, 5)) oneLeft.Ok(Utc(15, 9, spent), L);
            oneLeft.Paid = true;
            var letter = oneLeft.Take(Utc(15, 9, 5), W);
            var listening = oneLeft.Take(Utc(15, 9, 6), L);

            Add("T01", "Paid training: an active Ultimate course gets no free credits; no paid enrolment still does; buying mid-window keeps the credits already granted but opens no new window; when the package expires free practice returns from the next window",
                freeGets == 6 && untouched && kept == 5 && noNewWindow && reopened
                && letter.Kind == FreePracticeConsumeKind.NotCovered && listening.Kind == FreePracticeConsumeKind.Granted,
                $"no enrolment {freeGets}/6 granted; Ultimate {refused.Kind}, no window opened; bought mid-window kept {kept}/5 then {usedUp.Kind}, next window {afterWindow.Kind}; after expiry {back.Kind} on a fresh window: {reopened}; one unit left: Letter {letter.Kind}, Listening {listening.Kind}. Paid access is outside this rule and is never read or changed.");
        }

        {
            // Which packages count: the owner's list (Full, Ultimate, Crash, Mastery, Exam Prep, Quick Check, any other paid training) and what does not.
            (string Category, string Code)[] counted =
            [
                ("full_course", "ultimate-medicine"), ("full_course", "full-practice-nursing"), ("full_course", "full-tutorbook-pharmacy"),
                ("full_course", "full-condensed-medicine"), ("full_course_bundle", "full-nursing-premium"), ("crash_course", "crash-essential"),
                ("crash_course", "crash-complete"), ("crash_course_bundle", "crash-5letters"), ("writing_crash", "writing-crash"),
                ("writing_crash_bundle", "writing-crash-10"), ("speaking_crash", "speaking-crash"), ("combo_double", "double-special"),
                ("combo_mega", "mega-special"), ("foundation", "basic-english"), ("", "ultimate-allied-health"),
            ];
            (string Category, string Code, bool External)[] notCounted =
            [
                ("book", "tutor-book", false), ("recall_package", "listening-recalls", false), ("speaking_session", "speaking-1session", false),
                ("full_course", "full-handed-over", true), ("", Subscription.StandaloneAddonPlanId, false),
            ];
            string[] addOnsCounted = ["pkg_quick_check", "pkg_exam_prep_pro", "pkg_oet_mastery", "pkg_writing_ultimate", "pkg_speaking_ultimate"];
            string[] addOnsNot = ["pkg_writing_pro", "pkg_speaking_starter", "pkg_mock_3", "pkg_lr_pro", "addon-5-letters", "tutor-book-addon", "addon-extend-90"];

            var plansOk = counted.All(p => FreePracticePaidTraining.Classify(p.Category, p.Code, false).Counts)
                && notCounted.All(p => !FreePracticePaidTraining.Classify(p.Category, p.Code, p.External).Counts);
            var addOnsOk = addOnsCounted.All(c => FreePracticePaidTraining.ClassifyAddOn(c, "ai_package").Counts)
                && addOnsNot.All(c => !FreePracticePaidTraining.ClassifyAddOn(c, "ai_package").Counts);
            Add("T02", "Paid training: Full, Ultimate, Classic, Crash (incl. Writing and Speaking crash), combos, Basic English, Quick Check, Exam Prep Pro, OET Mastery, Writing Ultimate and Speaking Ultimate count; a book, recalls, a single session, practice-credit packs, mocks and top-ups do not",
                plansOk && addOnsOk,
                $"{counted.Length} course packages count, {notCounted.Length} do not; {addOnsCounted.Length} add-on packages count, {addOnsNot.Length} sampled ones do not. The full list, with every package of the store, is in Admin > Marketing > Free practice > Paid training.");
        }

        return rows;
    }
}

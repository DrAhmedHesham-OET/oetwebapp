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
/// On-demand, admin-only proof of the Free Practice Campaign's rules (owner-requested carve-out, 10 Nov 2026; never CI, never a
/// schedule, writes nothing, calls no provider). It runs the brief's own examples through the REAL pure rules
/// (<see cref="FreePracticeRules"/>, <see cref="FreePracticeLimit"/>) that the gatekeeper applies, using the brief's section 09
/// numbering where a scenario is a pure rule. Scenarios that need real attempts on a live account (paper upload, live Speaking,
/// parallel devices, cross-client) stay manual.
/// </summary>
internal static class FreePracticeSelfCheck
{
    private const int Allowance = 8;
    private static readonly TimeSpan Span = TimeSpan.FromHours(24);

    private static DateTimeOffset Utc(int day, int hour, int minute, int second = 0)
        => new(2026, 11, day, hour, minute, second, TimeSpan.Zero);

    /// <summary>One simulated account: spends units through the real rule and remembers the window.</summary>
    private sealed class Account
    {
        public FreePracticeWindowState? Window;

        public bool Take(DateTimeOffset at, out DateTimeOffset? blockedUntil)
        {
            var (next, blocked) = FreePracticeRules.ConsumeUnit(Window, at, Allowance, Span);
            blockedUntil = blocked;
            if (blocked is not null) return false;
            Window = next;
            return true;
        }

        public bool Take(DateTimeOffset at) => Take(at, out _);
    }

    public static IReadOnlyList<FreePracticeCheckRow> RunRules()
    {
        var rows = new List<FreePracticeCheckRow>();
        void Add(string id, string scenario, bool passed, string detail)
            => rows.Add(new FreePracticeCheckRow(id, scenario, passed, detail));

        // 02 - Mixed use across the four skills is ONE shared allowance of exactly 8 (the rule has no skill in it).
        {
            var account = new Account();
            var skills = new[] { "listening", "reading", "writing", "speaking", "listening", "reading", "writing", "speaking" };
            var granted = skills.Select((_, i) => account.Take(Utc(15, 9, i))).Count(ok => ok);
            var ninth = account.Take(Utc(15, 9, 30), out var until);
            Add("02", "Mixed use across all four skills totals exactly 8 combined attempts",
                granted == 8 && !ninth && until is not null,
                $"{granted} granted, 9th {(ninth ? "granted (wrong)" : "refused")}.");
        }

        // 05 - Eighth attempt 13:27:00 -> free restart exactly next day 13:27:00 (first attempt 09:00, so the cooldown overrides the 09:00 refresh).
        {
            var account = new Account();
            foreach (var at in new[] { Utc(15, 9, 0), Utc(15, 10, 0), Utc(15, 11, 0), Utc(15, 12, 0), Utc(15, 12, 30), Utc(15, 13, 0), Utc(15, 13, 15) })
            {
                account.Take(at);
            }
            var eighthOk = account.Take(Utc(15, 13, 27, 0));
            var beforeOk = account.Take(Utc(16, 13, 26, 59), out var early);
            var overridesRefresh = !account.Take(Utc(16, 9, 0));
            account.Take(Utc(15, 13, 28), out var until);
            var atOk = account.Take(Utc(16, 13, 27, 0));
            Add("05", "Eighth attempt 13:27:00 -> free practice returns exactly next day 13:27:00 (no 09:00 refresh)",
                eighthOk && until == Utc(16, 13, 27, 0) && early == Utc(16, 13, 27, 0) && !beforeOk && overridesRefresh && atOk,
                $"blocked until {until:O}; 13:26:59 {(beforeOk ? "granted (wrong)" : "refused")}; 13:27:00 {(atOk ? "granted" : "refused (wrong)")}.");
        }

        // 05b - No midnight reset: 8th attempt at 23:58 returns next day at 23:58, not at 00:00.
        {
            var account = new Account();
            for (var i = 0; i < 7; i++) account.Take(Utc(15, 20, i));
            account.Take(Utc(15, 23, 58));
            var midnight = account.Take(Utc(16, 0, 0));
            var justAfter = account.Take(Utc(16, 0, 1));
            account.Take(Utc(16, 12, 0), out var until);
            var returned = account.Take(Utc(16, 23, 58));
            Add("05b", "No midnight reset: 8th attempt at 23:58 returns the next day at 23:58",
                !midnight && !justAfter && until == Utc(16, 23, 58) && returned,
                $"00:00 {(midnight ? "granted (wrong)" : "refused")}; returns at {until:O}.");
        }

        // 06 - A partly used window refreshes 24 h after its FIRST use (4 used by 11:00, first attempt 09:00).
        {
            var account = new Account();
            account.Take(Utc(15, 9, 0));
            account.Take(Utc(15, 9, 30));
            account.Take(Utc(15, 10, 0));
            account.Take(Utc(15, 11, 0));
            var stillSame = account.Take(Utc(16, 8, 59)) && account.Window is { Used: 5 } same && same.StartedAt == Utc(15, 9, 0);
            var refreshed = account.Take(Utc(16, 9, 0)) && account.Window is { Used: 1 } fresh && fresh.StartedAt == Utc(16, 9, 0);
            Add("06", "A partly used 24 h window refreshes 24 h after its first use",
                stillSame && refreshed,
                $"08:59 keeps the window (5 used); 09:00 opens a fresh window ({account.Window?.Used} used).");
        }

        // 14 - Nothing tops the allowance up early: waiting less than a window changes nothing.
        {
            var account = new Account();
            for (var i = 0; i < 3; i++) account.Take(Utc(15, 9, i));
            account.Take(Utc(15, 20, 0));
            Add("14a", "No top-up before the window ends (login, refresh and restart never touch the rule)",
                account.Window is { Used: 4 } w && w.StartedAt == Utc(15, 9, 0),
                $"{account.Window?.Used} used, window opened {account.Window?.StartedAt:O}.");
        }

        // 17 - Compensation: giving back the last unit lifts the cooldown; a unit of an older window is never returned.
        {
            var account = new Account();
            for (var i = 0; i < 8; i++) account.Take(Utc(15, 9, i));
            var exhausted = account.Window is { CooldownUntil: not null };
            var lifted = FreePracticeRules.GiveBackUnit(account.Window!, Utc(15, 9, 7), Allowance);
            var older = FreePracticeRules.GiveBackUnit(account.Window!, Utc(14, 9, 0), Allowance);
            account.Window = lifted;
            var usableAgain = account.Take(Utc(15, 10, 0));
            Add("17", "A start that fails is compensated: the unit and the cooldown come back; an older window is untouched",
                exhausted && lifted is { Used: 7, CooldownUntil: null } && older.Used == 8 && usableAgain,
                $"after give-back {lifted.Used} used, cooldown {(lifted.CooldownUntil is null ? "lifted" : "still set (wrong)")}.");
        }

        // 11 / 12 / 13 - Waves: the brief's example, exactly.
        {
            var wave1 = Utc(15, 9, 0);
            var wave2 = Utc(21, 9, 0);
            var wave3 = Utc(25, 9, 0);
            var a = Utc(1, 8, 0);        // existing before wave 1
            var b = Utc(2, 8, 0);        // existing before wave 1
            var c = Utc(15, 10, 0);      // signed up while wave 1 was ON
            var d = Utc(19, 9, 0);       // registered while the campaign was OFF
            var e = Utc(21, 10, 0);      // registered after the second ON
            var f = Utc(25, 9, 30);      // registered after the third ON
            bool In(string mode, DateTimeOffset on, DateTimeOffset created) => FreePracticeRules.InAudience(mode, on, created);

            var first = In(FreePracticeAudience.FirstAll, wave1, a) && In(FreePracticeAudience.FirstAll, wave1, b) && In(FreePracticeAudience.FirstAll, wave1, c);
            Add("01", "First ON: every existing account and anyone who signs up while it is ON qualifies", first, "A, B (existing) and C (new) are covered by wave 1.");

            var second = !In(FreePracticeAudience.LaterNewOnly, wave2, a) && !In(FreePracticeAudience.LaterNewOnly, wave2, b)
                && !In(FreePracticeAudience.LaterNewOnly, wave2, c);
            Add("11", "After the second ON, older accounts never requalify (whatever they have left unused)", second, "A, B, C are not covered by wave 2.");

            var duringOff = !In(FreePracticeAudience.LaterNewOnly, wave2, d);
            Add("12", "An account registered while the campaign was OFF does not qualify at the next ON", duringOff, "D (registered during OFF) is not covered by wave 2.");

            var onlyNew = In(FreePracticeAudience.LaterNewOnly, wave2, e)
                && !In(FreePracticeAudience.LaterNewOnly, wave3, e)
                && In(FreePracticeAudience.LaterNewOnly, wave3, f);
            Add("13", "Only accounts registered after a later ON qualify for that wave; the third ON behaves the same", onlyNew,
                "E is covered by wave 2 only; F by wave 3 only.");

            var order = FreePracticeRules.AudienceForNextOn(0, false) == FreePracticeAudience.FirstAll
                && FreePracticeRules.AudienceForNextOn(1, true) == FreePracticeAudience.LaterNewOnly
                && FreePracticeRules.AudienceForNextOn(0, true) == FreePracticeAudience.LaterNewOnly
                && FreePracticeRules.AudienceForNextOn(3, true) == FreePracticeAudience.LaterNewOnly;
            Add("11b", "Only the first-ever ON is all-accounts; every later ON is new-accounts-only", order, "Next-ON audience by history.");
        }

        // 03 / 04 - The refusal text and its shape (no credits, counts or quota; a return time the client can localise).
        {
            var now = Utc(15, 14, 0);
            var returnAt = now + TimeSpan.FromMinutes(192);
            var error = FreePracticeLimit.Create(returnAt, now);
            var text = error.Message;
            var lower = text.ToLowerInvariant();
            var clean = !lower.Contains("credit") && !lower.Contains("quota") && !lower.Contains("token")
                && !lower.Contains("remaining") && !lower.Contains("trial") && !lower.Contains("used");
            var utcReturn = returnAt.UtcDateTime;
            var copy = text.StartsWith("Today's free practice limit reached. You have reached your free practice limit for today. You can resume free practice on ", StringComparison.Ordinal)
                && text.EndsWith($" at {utcReturn.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC.", StringComparison.Ordinal)
                && FreePracticeLimit.Title == "Today's free practice limit reached";
            var shape = error.StatusCode == StatusCodes.Status402PaymentRequired
                && error.ErrorCode == FreePracticeLimit.ErrorCode
                && error.FieldErrors.Any(f => f.Field == "returnAt")
                && error.FieldErrors.Any(f => f.Field == "serverNow");
            Add("04", "At the limit a non-paying account gets the brief's copy, with no credits, counts or quota, and a localisable return time",
                clean && copy && shape, text);
        }

        {
            var cases = new (int Seconds, string Expected)[] { (1, "00:00:01"), (59, "00:00:59"), (3600, "01:00:00"), (11_520, "03:12:00"), (86_400, "24:00:00") };
            var wrong = cases.Where(c => FreePracticeLimit.Countdown(TimeSpan.FromSeconds(c.Seconds)) != c.Expected).ToList();
            var rounding = FreePracticeLimit.Countdown(TimeSpan.FromMilliseconds(500)) == "00:00:01"
                && FreePracticeLimit.Countdown(TimeSpan.FromSeconds(-5)) == "00:00:00";
            Add("04b", "The live countdown is HH:MM:SS, rounds up to the second and never goes negative",
                wrong.Count == 0 && rounding, wrong.Count == 0 ? "All countdowns match." : $"Wrong for {string.Join(", ", wrong.Select(w => w.Seconds))} seconds.");
        }

        // Defensive rule: an allowance lowered below what a window already used still blocks.
        {
            var window = new FreePracticeWindowState(Utc(15, 9, 0), 8, null, null);
            var view = FreePracticeRules.Evaluate(window, Utc(15, 12, 0), 8, Span);
            Add("04c", "A window already at the allowance blocks until it refreshes, even without a stored cooldown",
                view.BlockedUntil == Utc(16, 9, 0), $"blocked until {view.BlockedUntil:O}.");
        }

        return rows;
    }
}

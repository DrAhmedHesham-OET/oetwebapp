using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Data;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// Corrects the free-practice return times stored by the rule before 7 Dec 2026 (owner requirement of 7 Dec 2026: "Correct previously
/// stored incorrect renewal timestamps without resetting consumed credits").
///
/// Until that rule, a used-up window's cooldown was anchored on the debit that used the allowance up - last use + the window length -
/// instead of the end of the window that started at the learner's first use. Every stored value is therefore later than the promise by
/// however long the learner took to spend the window (3m54s on the account that reported it), and the cooldown is what <see cref="FreePracticeRules.Evaluate"/> reads for an exhausted window, so the drift was the learner's actual wait.
///
/// This pass rewrites <see cref="FreePracticeWindow.CooldownUntil"/> to the end of the window that started at the learner's first use,
/// computed by the same <see cref="FreePracticeRules.WindowEnd"/> the runtime uses, in the learner's own time zone - so a day, week or
/// month window is corrected exactly, including across a clock change, and a fixed-length one is corrected exactly as before. Nothing else
/// is written: <c>WindowStartedAt</c>, <c>UsedCount</c> and <c>EighthUsedAt</c> are never touched, so no consumed credit is reset, refunded
/// or re-counted, and no window can open early. A row already at the right time is left alone, which makes the pass idempotent.
///
/// It runs at startup beside the other backfills rather than as a migration because the correction is per-learner calendar math: SQL
/// cannot reproduce a zone's day, week or month end faithfully, and guessing at one would write a plausible but wrong time.
/// </summary>
internal static class FreePracticeReturnTimeRepair
{
    internal readonly record struct Result(int Scanned, int Corrected, int Skipped);

    /// <summary>Runs the correction. A policy version a window no longer has is skipped and counted, never guessed at.</summary>
    internal static async Task<Result> EnsureAsync(LearnerDbContext db, ILogger? logger, CancellationToken ct = default)
    {
        var windows = await db.FreePracticeWindows
            .Where(w => w.CooldownUntil != null)
            .ToListAsync(ct);
        if (windows.Count == 0) return new Result(0, 0, 0);

        var policies = await db.FreePracticePolicyVersions.AsNoTracking()
            .Select(p => new { p.CampaignId, p.VersionNumber, p.WindowHours, p.Period })
            .ToListAsync(ct);
        var byVersion = policies
            .GroupBy(p => (p.CampaignId, p.VersionNumber))
            .ToDictionary(g => g.Key, g => g.First());

        var userIds = windows.Select(w => w.UserId).Distinct().ToList();
        var zones = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Timezone })
            .ToDictionaryAsync(u => u.Id, u => u.Timezone, ct);

        var now = DateTimeOffset.UtcNow;
        var corrected = 0;
        var skipped = 0;

        foreach (var window in windows)
        {
            if (!byVersion.TryGetValue((window.CampaignId, window.PolicyVersion), out var policy))
            {
                skipped++;
                continue;
            }

            var zone = FreePracticeZones.Find(
                LearnerTimeZone.Canonical(zones.GetValueOrDefault(window.UserId)) ?? LearnerTimeZone.DefaultZone);
            var correct = FreePracticeRules.WindowEnd(
                window.WindowStartedAt, policy.Period, TimeSpan.FromHours(policy.WindowHours), zone);
            var stored = window.CooldownUntil!.Value;
            if ((stored - correct).Duration() < TimeSpan.FromSeconds(1)) continue;

            window.CooldownUntil = correct;
            window.UpdatedAt = now;
            corrected++;
        }

        if (corrected > 0) await db.SaveChangesAsync(ct);

        logger?.LogInformation(
            "Free practice return times: {Scanned} stored cooldown(s) read, {Corrected} corrected to first use + the window length, {Skipped} skipped (policy version missing).",
            windows.Count, corrected, skipped);

        return new Result(windows.Count, corrected, skipped);
    }
}

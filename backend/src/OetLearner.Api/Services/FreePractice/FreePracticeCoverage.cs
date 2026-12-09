using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// "Does a Free Practice Campaign cover this account right now?", read straight from the stored rows. It exists for the gates that must
/// stand down while a campaign pays for practice (brief of 11 Nov 2026, "Final UI and Logic Updates"): there is no separate Free Mock
/// Sample, free-sample paper or free-tier window beside the campaign. Every free practice item is an ordinary practice item that spends
/// its normal weighted units from the one campaign pool and then falls through to the paid path or the limit state.
///
/// Only an ACTIVE campaign covers an account, never an account an administrator has blocked from it, and never one that holds paid training
/// (unless a window it opened earlier is still running). A paused, scheduled, draft or ended
/// campaign grants nothing, so the account is simply an ordinary one and the product's own rules (including a Free Mock Sample) apply again. The check is read-only and never opens or
/// closes a campaign; the gatekeeper does that lazily on its own reads.
/// </summary>
internal static class FreePracticeCoverage
{
    /// <summary>
    /// The pure rule, so the self-check proves the exact decision the gates take: an effectively active, not-yet-ended campaign covers a
    /// learner account that is inside its audience. Staff and anonymous visitors are never covered.
    /// </summary>
    internal static bool Decide(
        FreePracticeCampaign? campaign,
        string? audienceMode,
        DateTimeOffset? activatedAt,
        string? accountRole,
        DateTimeOffset? accountCreatedAt,
        DateTimeOffset now,
        bool excluded = false)
    {
        // A learner an administrator has blocked from the campaign is never covered: nothing is free for them, so the product's own rules apply.
        if (excluded) return false;
        if (campaign is null || !FreePracticeService.IsEffectivelyActive(campaign)) return false;
        if (campaign.CurrentActivationId is null || audienceMode is null || activatedAt is null) return false;
        if (campaign.ScheduledEndAt is { } end && end <= now) return false;
        if (accountCreatedAt is null || !string.Equals(accountRole, ApplicationUserRoles.Learner, StringComparison.Ordinal)) return false;
        return FreePracticeRules.InAudience(audienceMode, activatedAt.Value, accountCreatedAt.Value);
    }

    /// <summary>
    /// The one question every free-sample gate asks: must the separate free entitlement (Free Mock Sample, free-sample paper, Writing
    /// free-tier window) stand down for this account? Yes while an active campaign covers it and the admin keeps "Free Mock Samples count
    /// inside the campaign pool" on (default on; <c>free_practice.samples_inside_pool</c>).
    /// </summary>
    internal static async Task<bool> SamplesStandDownAsync(LearnerDbContext db, string? userId, CancellationToken ct)
        => TunableConfig.Tunables.FreePracticeSamplesInsidePool.Value && await CoversAsync(db, userId, ct);

    /// <summary>
    /// True when a campaign covers <paramref name="userId"/> now. Fail-open by design, like the rest of the campaign layer: a fault here
    /// answers "not covered" (the product's own rules apply) rather than blocking a learner from starting practice.
    /// </summary>
    internal static async Task<bool> CoversAsync(LearnerDbContext db, string? userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return false;

        // Master switch OFF or the one-time trial (8 Dec 2026): the weekly campaign covers nobody, and the trial pays only for its own
        // curated catalogue, so the separate free samples keep their own rules.
        if (!FreeTrialMode.IsWeeklyNow) return false;

        try
        {
            var rows = await db.FreePracticeCampaigns.AsNoTracking()
                .Where(c => c.State == FreePracticeStates.Active || c.Enabled)
                .ToListAsync(ct);
            var campaign = rows.FirstOrDefault(FreePracticeService.IsEffectivelyActive);
            if (campaign?.CurrentActivationId is not { } waveId) return false;

            var wave = await db.FreePracticeActivationWaves.AsNoTracking()
                .Where(w => w.Id == waveId)
                .Select(w => new { w.AudienceMode, w.ActivatedAt })
                .FirstOrDefaultAsync(ct);
            if (wave is null) return false;

            var account = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Role, u.CreatedAt, u.Timezone })
                .FirstOrDefaultAsync(ct);

            var excluded = await db.FreePracticeExclusions.AsNoTracking()
                .AnyAsync(e => e.CampaignId == campaign.Id && e.UserId == userId, ct);

            var now = DateTimeOffset.UtcNow;
            var covered = Decide(campaign, wave.AudienceMode, wave.ActivatedAt, account?.Role, account?.CreatedAt, now, excluded);

            // Paid training (5 Dec 2026): such a learner is covered only while a window of this campaign is still open (they keep what it holds
            // and no new window follows); otherwise they are an ordinary account and the product's own rules apply.
            return covered && await FreePracticePaidTraining.HasAsync(db, userId, now, ct)
                ? await FreePracticeService.HasOpenWindowAsync(db, campaign.Id, userId, account?.Timezone, now, ct)
                : covered;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}

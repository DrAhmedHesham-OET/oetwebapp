using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public class AdminAlertService(LearnerDbContext db)
{
    public async Task<AdminAlertSummaryResponse> GetAlertsAsync(CancellationToken ct)
    {
        var alerts = new List<AdminAlertItemResponse>();
        var now = DateTimeOffset.UtcNow;

        // SLA overdue reviews
        var overdueReviews = await db.ReviewRequests
            .AsNoTracking()
            .Where(rr => rr.State == ReviewRequestState.InReview && rr.CompletedAt == null)
            .CountAsync(ct);
        if (overdueReviews > 0)
            alerts.Add(new AdminAlertItemResponse("sla_overdue", "warning", "Active Reviews", $"{overdueReviews} reviews in progress", "/admin/review-ops", now));

        // Stuck reviews (queued > 48h)
        var stuckThreshold = now.AddHours(-48);
        var stuckReviews = await db.ReviewRequests
            .AsNoTracking()
            .Where(rr => rr.State == ReviewRequestState.Queued && rr.CreatedAt < stuckThreshold)
            .CountAsync(ct);
        if (stuckReviews > 0)
            alerts.Add(new AdminAlertItemResponse("stuck_reviews", "warning", "Stuck Reviews", $"{stuckReviews} reviews queued >48 hours", "/admin/review-ops", now));

        // Pending escalation count
        var pendingEscalations = await db.Set<ReviewEscalation>()
            .AsNoTracking()
            .Where(e => e.Status == "pending")
            .CountAsync(ct);
        if (pendingEscalations > 0)
            alerts.Add(new AdminAlertItemResponse("pending_escalations", "warning", "Pending Escalations", $"{pendingEscalations} escalations need review", "/admin/escalations", now));

        // Pending freeze requests
        var pendingFreezes = await db.Set<AccountFreezeRecord>()
            .AsNoTracking()
            .Where(f => f.Status == FreezeStatus.PendingApproval)
            .CountAsync(ct);
        if (pendingFreezes > 0)
            alerts.Add(new AdminAlertItemResponse("pending_freezes", "info", "Pending Freezes", $"{pendingFreezes} subscription freeze requests", "/admin/freeze", now));

        // Publish request backlog
        var pendingPublish = await db.ContentItems
            .AsNoTracking()
            .Where(c => c.Status == ContentStatus.EditorReview || c.Status == ContentStatus.PublisherApproval)
            .CountAsync(ct);
        if (pendingPublish >= 5)
            alerts.Add(new AdminAlertItemResponse("publish_backlog", "warning", "Publish Backlog", $"{pendingPublish} items awaiting review/publish", "/admin/content/publish-requests", now));
        else if (pendingPublish > 0)
            alerts.Add(new AdminAlertItemResponse("publish_backlog", "info", "Publish Backlog", $"{pendingPublish} items awaiting review/publish", "/admin/content/publish-requests", now));

        // Security spec §4.4: impossible-travel sign-ins in the last 24h
        var last24h = now.AddHours(-24);
        var impossibleTravelCount = await db.SecurityEvents.AsNoTracking()
            .Where(e => e.Kind == SecurityEventKinds.RiskImpossibleTravel && e.OccurredAt >= last24h)
            .CountAsync(ct);
        if (impossibleTravelCount > 0)
            alerts.Add(new AdminAlertItemResponse("impossible_travel", "critical", "Impossible Travel", $"{impossibleTravelCount} sign-in(s) flagged for impossible travel in the last 24h", "/admin/security", now));

        // Refresh-token family reuse — the strongest signal of a copied/stolen
        // session (simultaneous use from two places)
        var reuseCount = await db.SecurityEvents.AsNoTracking()
            .Where(e => e.Kind == SecurityEventKinds.AuthRefreshReuseDetected && e.OccurredAt >= last24h)
            .CountAsync(ct);
        if (reuseCount > 0)
            alerts.Add(new AdminAlertItemResponse("refresh_reuse_detected", "critical", "Refresh Token Reuse", $"{reuseCount} refresh-token reuse event(s) in the last 24h — possible session theft", "/admin/security", now));

        // Device churn: change attempts blocked by the cooldown, last 7 days
        var last7d = now.AddDays(-7);
        var deviceCooldownBlocks = await db.SecurityEvents.AsNoTracking()
            .Where(e => e.Kind == SecurityEventKinds.DeviceChangeBlockedCooldown && e.OccurredAt >= last7d)
            .CountAsync(ct);
        if (deviceCooldownBlocks > 0)
            alerts.Add(new AdminAlertItemResponse("device_change_cooldown", "warning", "Device Change Cooldown Hits", $"{deviceCooldownBlocks} device-change attempt(s) blocked by cooldown in the last 7 days", "/admin/security", now));

        // Capture/tamper signals from video playback in the last 24h
        var captureEventsCount = await db.VideoProtectionEvents.AsNoTracking()
            .Where(e => (e.Kind == VideoProtectionKinds.CaptureDetected
                    || e.Kind == VideoProtectionKinds.ScreenshotDetected
                    || e.Kind == VideoProtectionKinds.WatermarkTampered)
                && e.OccurredAt >= last24h)
            .CountAsync(ct);
        if (captureEventsCount > 0)
            alerts.Add(new AdminAlertItemResponse("capture_protection_triggered", "warning", "Capture Protection Triggered", $"{captureEventsCount} capture/tamper event(s) in the last 24h", "/admin/security", now));

        // Mass playback: an account starting an abnormal number of NEW
        // playback sessions in 24h (each PlaybackSessionStarted event is a
        // genuinely new session — VideoPlaybackSessionService only logs it
        // on issuance of a new/expired session, not on renew or re-use of a
        // still-active one) is a signal of bulk downloading/content
        // extraction rather than normal viewing. Threshold chosen the same
        // way SignInRiskService picks its device-churn threshold (5 distinct
        // device families / 7 days => "frequent_sign_ins"), scaled up for
        // playback's naturally higher event volume: normal viewing is capped
        // by VideoPlaybackSessionService.MaxConcurrentDistinctVideos (3
        // concurrent), so even a heavy binge-watcher rarely starts more than
        // a couple dozen distinct/renewed-after-expiry sessions in one day —
        // 40 is comfortably above that range.
        const int massPlaybackThreshold = 40;
        var massPlaybackAccounts = await db.SecurityEvents.AsNoTracking()
            .Where(e => e.Kind == SecurityEventKinds.PlaybackSessionStarted && e.OccurredAt >= last24h && e.AuthAccountId != null)
            .GroupBy(e => e.AuthAccountId)
            .Where(g => g.Count() >= massPlaybackThreshold)
            .CountAsync(ct);
        if (massPlaybackAccounts > 0)
            alerts.Add(new AdminAlertItemResponse("mass_playback", "warning", "Mass Playback Volume", $"{massPlaybackAccounts} account(s) started {massPlaybackThreshold}+ playback sessions in the last 24h", "/admin/security", now));

        // Payment fulfilment queue — paid orders waiting for admin hand-over.
        // Generated ONLY from successful payment records (Status=Pending + pending_manual/pending_verification),
        // never from cart / draft scaffolds. Cart-only learners have Draft subscriptions which
        // are excluded here by the Status filter. Count drives the dashboard alert and
        // Billing Ops badge until the admin fulfills/verifies.
        var pendingFulfilmentCount = await db.Subscriptions.AsNoTracking()
            .Where(s => s.Status == SubscriptionStatus.Pending
                && (s.FulfilmentStatus == FulfilmentStatuses.PendingManual
                    || s.FulfilmentStatus == FulfilmentStatuses.PendingVerification))
            .CountAsync(ct);
        if (pendingFulfilmentCount > 0)
        {
            alerts.Add(new AdminAlertItemResponse(
                "pending_fulfilment",
                "warning",
                "Pending Fulfilment",
                $"{pendingFulfilmentCount} paid order(s) waiting for fulfilment",
                "/admin/billing/manual-payments?tab=fulfilment",
                now));
        }

        // Payment proofs pending review (manual gateway receipts + learner uploads awaiting verification)
        var pendingProofsCount = await db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.Status == "pending" || r.Status == "needs_review")
            .CountAsync(ct);
        if (pendingProofsCount > 0)
        {
            alerts.Add(new AdminAlertItemResponse(
                "pending_payment_proofs",
                "info",
                "Payment Proofs",
                $"{pendingProofsCount} payment proof(s) pending review",
                "/admin/billing/manual-payments?tab=proofs",
                now));
        }

        try { await AddSamiOpenCodeAlertsAsync(alerts, now, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort: a capacity-alert fault must never take the whole admin alert list down.
            alerts.Add(new AdminAlertItemResponse("sami_capacity_alerts_unavailable", "warning", "Sami Capacity Alerts Unavailable",
                "The Sami allowance and failure checks could not run; check the OpenCode console directly.", "/admin/ai-assistant/analytics", now));
        }

        var criticalCount = alerts.Count(a => a.Severity == "critical");
        var warningCount = alerts.Count(a => a.Severity == "warning");
        var infoCount = alerts.Count(a => a.Severity == "info");

        return new AdminAlertSummaryResponse(alerts, criticalCount, warningCount, infoCount, now);
    }

    // Sami runs on the OpenCode Go account (owner request 2026-10-17, launch capacity). Alert-only: nothing here
    // blocks, reorders or caps a call. OpenCode exposes no usage API, so the allowance is ESTIMATED from the
    // recorded cost of every OpenCode call against the smaller Go-plan ($10) per-model limits (5h = 20%,
    // weekly = 50%, monthly = 100% of the monthly dollar limit); the OpenCode console is the truth. On Go Plus
    // the real limits are higher (DeepSeek x2, GLM x3), so this errs early.
    // ponytail: 11 indexed queries per alert load, add a short cache if the admin dashboard polls hard.
    private async Task AddSamiOpenCodeAlertsAsync(List<AdminAlertItemResponse> alerts, DateTimeOffset now, CancellationToken ct)
    {
        const string route = "/admin/ai-assistant/analytics";
        var hourAgo = now.AddHours(-1);
        var dayAgo = now.AddHours(-24);

        // Candidate-facing Sami traffic on OpenCode only (admin/expert comparison runs never raise these).
        var sami = db.AiUsageRecords.AsNoTracking().Where(r => r.ProviderId == "opencode"
            && (r.FeatureCode == AiFeatureCodes.AiAssistantLearner || r.FeatureCode.StartsWith("companion.")));

        var hourCalls = await sami.CountAsync(r => r.CreatedAt >= hourAgo && r.Outcome != AiCallOutcome.Cancelled, ct);
        var hourFailed = await sami.CountAsync(r => r.CreatedAt >= hourAgo
            && r.Outcome != AiCallOutcome.Cancelled && r.Outcome != AiCallOutcome.Success, ct);
        if (hourCalls >= 10 && hourFailed * 10 >= hourCalls)
            alerts.Add(new AdminAlertItemResponse("sami_failed_requests",
                hourFailed * 4 >= hourCalls ? "critical" : "warning", "Sami Failed Requests",
                $"{hourFailed} of {hourCalls} Sami model calls failed in the last hour", route, now));

        var throttled = await sami.CountAsync(r => r.CreatedAt >= dayAgo
            && (r.ErrorCode == "provider_429" || r.ErrorCode == "quota_exhausted"), ct);
        if (throttled > 0)
            alerts.Add(new AdminAlertItemResponse("sami_provider_throttled", "critical", "Sami Provider Throttled",
                $"{throttled} Sami call(s) were throttled or hit a quota in the last 24h — check the OpenCode console allowance and balance", route, now));

        var priorHourly = await sami.CountAsync(r => r.CreatedAt >= dayAgo && r.CreatedAt < hourAgo, ct) / 23.0;
        if (hourCalls >= 300 && hourCalls > 3 * priorHourly)
            alerts.Add(new AdminAlertItemResponse("sami_usage_spike", "warning", "Sami Usage Spike",
                $"{hourCalls} Sami calls in the last hour against about {priorHourly:0} per hour over the previous 24h", route, now));

        var since5h = now.AddHours(-5);
        var since7d = now.AddDays(-7);
        var since30d = now.AddDays(-30);
        foreach (var (label, key, monthlyUsd) in new[] { ("DeepSeek V4.1 Flash", "deepseek-v4.1-flash", 80m), ("GLM-5.3-Flash", "glm-5.3-flash", 60m) })
        {
            var pool = db.AiUsageRecords.AsNoTracking().Where(r => r.ProviderId == "opencode"
                && r.CreatedAt >= since30d && r.Model != null && r.Model.Contains(key));
            var used5h = await pool.Where(r => r.CreatedAt >= since5h).SumAsync(r => r.CostEstimateUsd, ct);
            var used7d = await pool.Where(r => r.CreatedAt >= since7d).SumAsync(r => r.CostEstimateUsd, ct);
            var used30d = await pool.SumAsync(r => r.CostEstimateUsd, ct);

            var ratio = new[] { used5h / (monthlyUsd * 0.2m), used7d / (monthlyUsd * 0.5m), used30d / monthlyUsd }.Max();
            alerts.Add(new AdminAlertItemResponse("sami_opencode_allowance",
                ratio >= 0.9m ? "critical" : ratio >= 0.75m ? "warning" : "info",
                $"Sami allowance (estimate): {label}",
                $"Used ${used5h:0.00} of ${monthlyUsd * 0.2m:0} (5h), ${used7d:0.00} of ${monthlyUsd * 0.5m:0} (7d), ${used30d:0.00} of ${monthlyUsd:0} (30d) on the $10 Go plan. Estimated from recorded cost; the OpenCode console is the truth.",
                route, now));
        }
    }
}

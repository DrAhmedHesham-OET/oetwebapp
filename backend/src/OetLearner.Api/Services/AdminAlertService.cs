using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiReporting;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Placement.Engine;

namespace OetLearner.Api.Services;

public class AdminAlertService(LearnerDbContext db, IAiMonitoringService monitoring, PlacementOpsService placementOps)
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
        var stuckHours = OetLearner.Api.Services.TunableConfig.Tunables.NotifyAlertStuckReviewHours.Value;
        var stuckThreshold = now.AddHours(-stuckHours);
        var stuckReviews = await db.ReviewRequests
            .AsNoTracking()
            .Where(rr => rr.State == ReviewRequestState.Queued && rr.CreatedAt < stuckThreshold)
            .CountAsync(ct);
        if (stuckReviews > 0)
            alerts.Add(new AdminAlertItemResponse("stuck_reviews", "warning", "Stuck Reviews", $"{stuckReviews} reviews queued >{stuckHours} hours", "/admin/review-ops", now));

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

        // Webinars (owner brief 21 Nov 2026): invitations that failed or are unconfirmed, and registrations Zoom refused.
        var webinarEmailIssues = await db.WebinarMessages.AsNoTracking()
            .CountAsync(m => (m.Status == WebinarMessageStatuses.Failed || m.Status == WebinarMessageStatuses.Unconfirmed)
                             && m.Kind != WebinarMessageKinds.Test && m.Kind != "alert" && m.CreatedAt >= now.AddDays(-14), ct);
        var webinarZoomIssues = await db.WebinarRegistrations.AsNoTracking()
            .CountAsync(r => r.Status == WebinarRegistrationStatuses.Failed && r.CreatedAt >= now.AddDays(-14), ct);
        if (webinarEmailIssues + webinarZoomIssues > 0)
            alerts.Add(new AdminAlertItemResponse("webinar_delivery", "warning", "Webinar invitations",
                $"{webinarEmailIssues} email(s) failed or unconfirmed, {webinarZoomIssues} Zoom registration(s) failed in the last 14 days", "/admin/webinars", now));

        // Publish request backlog
        var pendingPublish = await db.ContentItems
            .AsNoTracking()
            .Where(c => c.Status == ContentStatus.EditorReview || c.Status == ContentStatus.PublisherApproval)
            .CountAsync(ct);
        if (pendingPublish >= OetLearner.Api.Services.TunableConfig.Tunables.NotifyAlertPublishBacklogWarn.Value)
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
        var deviceChurnDays = OetLearner.Api.Services.TunableConfig.Tunables.NotifyAlertDeviceChurnDays.Value;
        var last7d = now.AddDays(-deviceChurnDays);
        var deviceCooldownBlocks = await db.SecurityEvents.AsNoTracking()
            .Where(e => e.Kind == SecurityEventKinds.DeviceChangeBlockedCooldown && e.OccurredAt >= last7d)
            .CountAsync(ct);
        if (deviceCooldownBlocks > 0)
            alerts.Add(new AdminAlertItemResponse("device_change_cooldown", "warning", "Device Change Cooldown Hits", $"{deviceCooldownBlocks} device-change attempt(s) blocked by cooldown in the last {deviceChurnDays} days", "/admin/security", now));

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
        var massPlaybackThreshold = OetLearner.Api.Services.TunableConfig.Tunables.NotifyAlertMassPlaybackSessions.Value;
        var massPlaybackAccounts = await db.SecurityEvents.AsNoTracking()
            .Where(e => e.Kind == SecurityEventKinds.PlaybackSessionStarted && e.OccurredAt >= last24h && e.AuthAccountId != null)
            .GroupBy(e => e.AuthAccountId)
            .Where(g => g.Count() >= massPlaybackThreshold)
            .CountAsync(ct);
        if (massPlaybackAccounts > 0)
            alerts.Add(new AdminAlertItemResponse("mass_playback", "warning", "Mass Playback Volume", $"{massPlaybackAccounts} account(s) started {massPlaybackThreshold}+ playback sessions in the last 24h", "/admin/security", now));

        // Payment fulfilment queue — paid orders waiting for admin hand-over. The count comes from the SAME query
        // the Orders > Fulfilment queue lists (PendingFulfilmentQueue): only genuine paid orders (a completed
        // gateway payment or an approved/paid proof), never cart / draft scaffolds and never unverified proofs
        // (those have their own alert below). It drops as soon as the admin fulfils an order.
        var pendingFulfilmentCount = await PendingFulfilmentQueue
            .Query(db, now - PendingFulfilmentQueue.StaleProcessingClaimWindow)
            .AsNoTracking()
            .CountAsync(ct);
        if (pendingFulfilmentCount > 0)
        {
            alerts.Add(new AdminAlertItemResponse(
                "pending_fulfilment",
                "warning",
                "Pending Fulfilment",
                $"{pendingFulfilmentCount} paid order(s) waiting for fulfilment",
                "/admin/billing/orders?view=orders&tab=fulfilment",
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
                "/admin/billing/orders?view=orders&tab=proofs",
                now));
        }

        try { await AddSamiOpenCodeAlertsAsync(alerts, now, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort: a capacity-alert fault must never take the whole admin alert list down.
            alerts.Add(new AdminAlertItemResponse("sami_capacity_alerts_unavailable", "warning", "Sami Capacity Alerts Unavailable",
                "The Sami allowance and failure checks could not run; check the OpenCode console directly.", "/admin/ai-assistant/analytics", now));
        }

        // Paper-Based OCR failure rate / cost spike and abnormal reviewer token use (owner directive 2026-10-17).
        try
        {
            foreach (var alert in await monitoring.LiveAlertsAsync(now, ct))
                alerts.Add(new AdminAlertItemResponse(alert.Code, alert.Severity, alert.Title, alert.Detail, alert.Route, now));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            alerts.Add(new AdminAlertItemResponse("ai_monitoring_alerts_unavailable", "warning", "AI Monitoring Alerts Unavailable",
                "The OCR and reviewer-token checks could not run; open Paper-Based Writing and AI Pipelines to read them directly.", "/admin/writing/paper#ocr-monitor", now));
        }

        // Placement test launch alerts (owner closure specification, section 18.3): readiness, server-error
        // rate, media failures, refused recordings, stuck assessments and cost per attempt.
        try
        {
            foreach (var alert in await placementOps.GetAlertsAsync(ct))
                alerts.Add(new AdminAlertItemResponse(alert.Code, alert.Severity, alert.Title, alert.Detail, PlacementOpsService.AlertRoute, now));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            alerts.Add(new AdminAlertItemResponse("placement_alerts_unavailable", "warning", "Placement Alerts Unavailable",
                "The placement test checks could not run; open Admin > Placement to read them directly.", PlacementOpsService.AlertRoute, now));
        }

        var criticalCount = alerts.Count(a => a.Severity == "critical");
        var warningCount = alerts.Count(a => a.Severity == "warning");
        var infoCount = alerts.Count(a => a.Severity == "info");

        return new AdminAlertSummaryResponse(alerts, criticalCount, warningCount, infoCount, now);
    }

    // Sami runs on the OpenCode Go account (owner request 2026-10-17, launch capacity). Alert-only: nothing here
    // blocks, reorders or caps a call. OpenCode exposes no usage API, so the allowance is ESTIMATED from the
    // recorded cost of every OpenCode call against the Go Plus per-model limits in SamiOpenCodePlan (5h = 20%,
    // weekly = 50%, monthly = 100% of the monthly dollar limit); the OpenCode console is the truth.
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
        if (hourCalls >= OetLearner.Api.Services.TunableConfig.Tunables.AiMonitorMinSamples.Value
            && hourFailed * 100.0 >= hourCalls * OetLearner.Api.Services.TunableConfig.Tunables.AiMonitorSamiFailWarnPct.Value)
            alerts.Add(new AdminAlertItemResponse("sami_failed_requests",
                hourFailed * 100.0 >= hourCalls * OetLearner.Api.Services.TunableConfig.Tunables.AiMonitorSamiFailCriticalPct.Value ? "critical" : "warning", "Sami Failed Requests",
                $"{hourFailed} of {hourCalls} Sami model calls failed in the last hour", route, now));

        var throttled = await sami.CountAsync(r => r.CreatedAt >= dayAgo
            && (r.ErrorCode == "provider_429" || r.ErrorCode == "quota_exhausted"), ct);
        if (throttled > 0)
            alerts.Add(new AdminAlertItemResponse("sami_provider_throttled", "critical", "Sami Provider Throttled",
                $"{throttled} Sami call(s) were throttled or hit a quota in the last 24h — check the OpenCode console allowance and balance", route, now));

        var priorHourly = await sami.CountAsync(r => r.CreatedAt >= dayAgo && r.CreatedAt < hourAgo, ct) / 23.0;
        if (hourCalls >= OetLearner.Api.Services.TunableConfig.Tunables.AiMonitorSamiSpikeMinCalls.Value
            && hourCalls > OetLearner.Api.Services.TunableConfig.Tunables.AiMonitorSamiSpikeMultiple.Value * priorHourly)
            alerts.Add(new AdminAlertItemResponse("sami_usage_spike", "warning", "Sami Usage Spike",
                $"{hourCalls} Sami calls in the last hour against about {priorHourly:0} per hour over the previous 24h", route, now));

        // The owner upgraded to Go Plus on 2026-10-17; the limits live in SamiOpenCodePlan, shared with the monitor.
        foreach (var line in await monitoring.SamiAllowanceAsync(now, ct))
        {
            alerts.Add(new AdminAlertItemResponse("sami_opencode_allowance",
                line.Ratio >= OetLearner.Api.Services.TunableConfig.Tunables.AiMonitorAllowanceCriticalPct.Value / 100.0 ? "critical"
                    : line.Ratio >= OetLearner.Api.Services.TunableConfig.Tunables.AiMonitorAllowanceWarnPct.Value / 100.0 ? "warning" : "info",
                $"Sami allowance (estimate): {line.Label}",
                $"Used ${line.Used5hUsd:0.00} of ${line.Limit5hUsd:0} (5h), ${line.Used7dUsd:0.00} of ${line.Limit7dUsd:0} (7d), ${line.Used30dUsd:0.00} of ${line.Limit30dUsd:0} (30d) on the {SamiOpenCodePlan.Name} plan. Estimated from recorded cost; the OpenCode console is the truth.",
                route, now));
        }
    }
}

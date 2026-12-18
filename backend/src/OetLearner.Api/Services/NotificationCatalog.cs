using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public sealed record NotificationChannelDefaults(
    bool InAppEnabled,
    bool EmailEnabled,
    bool PushEnabled,
    NotificationEmailMode EmailMode);

public sealed record NotificationCatalogEntry(
    NotificationEventKey Key,
    string AudienceRole,
    string Category,
    string Label,
    string Description,
    NotificationSeverity DefaultSeverity,
    NotificationChannelDefaults DefaultChannels)
{
    /// <summary>The candidate-facing group of a learner event (null for expert / admin events). See <see cref="NotificationGroups"/>.</summary>
    public NotificationGroup? Group => NotificationGroups.GroupOf(Key);
}

public static class NotificationCatalog
{
    public const string GlobalPolicyEventKey = "__global__";

    private static readonly IReadOnlyDictionary<NotificationEventKey, NotificationCatalogEntry> Entries =
        BuildEntries().ToDictionary(entry => entry.Key);

    public static IReadOnlyCollection<NotificationCatalogEntry> All => Entries.Values.OrderBy(entry => entry.AudienceRole).ThenBy(entry => entry.Category).ThenBy(entry => entry.Label).ToArray();

    public static NotificationCatalogEntry Get(NotificationEventKey key)
        => Entries[key];

    public static string? TryGetCategory(NotificationEventKey key)
        => Entries.TryGetValue(key, out var entry) ? entry.Category : null;

    public static bool TryParseKey(string value, out NotificationEventKey key)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            key = default;
            return false;
        }

        var normalizedValue = value.Trim();
        foreach (var candidate in Entries.Keys)
        {
            if (!string.Equals(GetKey(candidate), normalizedValue, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            key = candidate;
            return true;
        }

        key = default;
        return false;
    }

    public static string GetKey(NotificationEventKey key)
        => Enum.GetName(key) ?? key.ToString();

    public static IReadOnlyList<AdminNotificationCatalogEntry> ToAdminEntries()
        => All
            .Select(entry => new AdminNotificationCatalogEntry(
                GetKey(entry.Key),
                entry.AudienceRole,
                entry.Category,
                entry.Label,
                entry.Description,
                NormalizeSeverity(entry.DefaultSeverity),
                entry.DefaultChannels.InAppEnabled,
                entry.DefaultChannels.EmailEnabled,
                entry.DefaultChannels.PushEnabled,
                false,
                false,
                NormalizeEmailMode(entry.DefaultChannels.EmailMode),
                IsPolicyProtected(entry),
                entry.Group is { } group ? NotificationGroups.KeyOf(group) : null))
            .ToArray();

    public static bool IsPolicyProtected(NotificationEventKey key)
        => IsPolicyProtected(Get(key));

    public static bool IsPolicyProtected(NotificationCatalogEntry entry)
        => ProtectedEventKeys.Contains(entry.Key)
            || entry.DefaultSeverity == NotificationSeverity.Critical
            || string.Equals(entry.Category, "security", StringComparison.OrdinalIgnoreCase);

    private static readonly IReadOnlySet<NotificationEventKey> ProtectedEventKeys = new HashSet<NotificationEventKey>
    {
        NotificationEventKey.LearnerEmailVerificationRequested,
        NotificationEventKey.LearnerPasswordResetRequested,
        NotificationEventKey.LearnerInvoiceGenerated,
        NotificationEventKey.LearnerPaymentSucceeded,
        NotificationEventKey.LearnerRefundProcessed,
        NotificationEventKey.LearnerAccessGranted,
        NotificationEventKey.LearnerAccessGrantedEmail,

        // Subscription freeze (owner handover 2 Nov 2026): starting and resuming a freeze are essential transactional
        // messages the candidate must always receive, whatever the notification preferences say.
        NotificationEventKey.LearnerFreezeStarted,
        NotificationEventKey.LearnerFreezeEnded,

        // Speaking booking workflow contract: confirmation, access/reminder,
        // and the tutor-side assignment/reminder cannot be disabled or
        // frequency-capped by a preference or admin policy override.
        NotificationEventKey.LearnerPrivateSpeakingBooked,
        NotificationEventKey.LearnerPrivateSpeakingReminder,
        NotificationEventKey.LearnerPrivateSpeakingRescheduled,
        NotificationEventKey.ExpertPrivateSpeakingAssigned,
        NotificationEventKey.ExpertPrivateSpeakingReminder,
        NotificationEventKey.ExpertPrivateSpeakingRescheduled,
        NotificationEventKey.LearnerMockScheduled,
        NotificationEventKey.LearnerMockReminder1h,
        NotificationEventKey.ExpertSpeakingSessionAssigned,
        NotificationEventKey.ExpertMockReminder1h
    };

    public static string BuildTitle(NotificationEventKey key, IReadOnlyDictionary<string, string?> tokens)
        => key switch
        {
            NotificationEventKey.LearnerEvaluationCompleted => $"Your {ReadToken(tokens, "subtest", "practice")} evaluation is ready",
            NotificationEventKey.LearnerEvaluationFailed => $"We could not finish your {ReadToken(tokens, "subtest", "practice")} evaluation",
            NotificationEventKey.LearnerMockReportReady => "Your mock report is ready",
            NotificationEventKey.LearnerMockScheduled => "Your Full Mock Speaking session is confirmed",
            NotificationEventKey.ExpertSpeakingSessionAssigned => "A Full Mock Speaking session is assigned to you",
            NotificationEventKey.LearnerReviewRequested => "Your tutor review request has been received",
            NotificationEventKey.LearnerReviewCompleted => $"Your {ReadToken(tokens, "subtest", "review")} tutor review is ready",
            NotificationEventKey.LearnerReviewReworkRequested => "Your tutor reviewer requested follow-up work",
            NotificationEventKey.LearnerStudyPlanRegenerated => ReadToken(tokens, "title", "Your study plan has been refreshed"),
            NotificationEventKey.LearnerStudyPlanDueReminder => $"Study plan reminder: {ReadToken(tokens, "itemTitle", "next task")}",
            NotificationEventKey.LearnerCompanionReminder => $"Reminder: {ReadToken(tokens, "itemTitle", "your reminder")}",
            NotificationEventKey.LearnerCompanionWeeklyProgress => "Your weekly progress",
            NotificationEventKey.LearnerCompanionPositiveMoment => $"Well done: {ReadToken(tokens, "achievement", "a real milestone")}",
            NotificationEventKey.LearnerReadinessUpdated => "Your readiness snapshot has been updated",
            NotificationEventKey.LearnerInvoiceFailed => "Payment issue: your latest invoice failed",
            NotificationEventKey.LearnerSubscriptionChanged => "Your subscription status changed",
            NotificationEventKey.LearnerAccountStatusChanged => "Your account status changed",
            NotificationEventKey.LearnerFreezeRequested => "Your freeze request has been received",
            NotificationEventKey.LearnerFreezeApproved => "Your freeze request has been approved",
            NotificationEventKey.LearnerFreezeRejected => "Your freeze request was rejected",
            NotificationEventKey.LearnerFreezeStarted => "Your freeze is now active",
            NotificationEventKey.LearnerFreezeEnded => "Your subscription has resumed",
            NotificationEventKey.ExpertReviewAssigned => "A review has been assigned to you",
            NotificationEventKey.ExpertReviewClaimed => "Review claimed",
            NotificationEventKey.ExpertReviewReleased => "Review released back to the queue",
            NotificationEventKey.ExpertReviewReassigned => "A review has been reassigned",
            NotificationEventKey.ExpertReviewOverdue => "A review in your queue is overdue",
            NotificationEventKey.ExpertReviewReworkRequested => "Admin requested review rework",
            NotificationEventKey.ExpertCalibrationAvailable => "A calibration case is ready for you",
            NotificationEventKey.ExpertCalibrationResult => "Your calibration result is ready",
            NotificationEventKey.ExpertScheduleChanged => "Your review schedule changed",
            NotificationEventKey.AdminReviewOpsAction => "Review operations update",
            NotificationEventKey.AdminUserLifecycleAction => "User lifecycle action completed",
            NotificationEventKey.AdminBillingFailureAlert => "Billing failures need attention",
            NotificationEventKey.AdminManualPaymentProofSubmitted => $"Payment proof to verify: {ReadToken(tokens, "learnerName", "a learner")} - {ReadToken(tokens, "total", "amount not recorded")}",
            NotificationEventKey.AdminOnlinePaymentVerified => $"Payment confirmed: {ReadToken(tokens, "learnerName", "a learner")} - {ReadToken(tokens, "total", "amount not recorded")}",
            NotificationEventKey.AdminAiBudgetAlert => "AI budget threshold reached",
            NotificationEventKey.AdminFeatureFlagChanged => "Feature flag configuration changed",
            NotificationEventKey.AdminAiConfigChanged => "AI evaluation config changed",
            NotificationEventKey.AdminStuckJobAlert => "A background job is stuck",
            NotificationEventKey.AdminNotificationDeliveryFailureAlert => "Notification delivery failures need attention",
            NotificationEventKey.AdminFreezePolicyChanged => "Freeze policy updated",
            NotificationEventKey.AdminFreezeLifecycleAction => "Freeze lifecycle action completed",
            NotificationEventKey.AdminSecurityRiskAlert => "High-risk sign-in blocked",
            NotificationEventKey.AdminPlacementAlert => "Placement test needs attention",
            NotificationEventKey.LearnerPrivateSpeakingBooked => $"Private speaking session booked with {ReadToken(tokens, "tutorName", "your tutor")}",
            NotificationEventKey.LearnerPrivateSpeakingReminder => $"Upcoming session with {ReadToken(tokens, "tutorName", "your tutor")} in {ReadReminderTimeUntil(tokens)}",
            NotificationEventKey.LearnerPrivateSpeakingCancelled => "Your private speaking session has been cancelled",
            NotificationEventKey.LearnerPrivateSpeakingRescheduled => "Your private speaking session has been rescheduled",
            NotificationEventKey.LearnerPrivateSpeakingNoShow => "You were marked as a no-show for your private speaking session",
            NotificationEventKey.ExpertPrivateSpeakingAssigned => $"New private speaking session booked for {ReadToken(tokens, "sessionTime", "upcoming")}",
            NotificationEventKey.ExpertPrivateSpeakingReminder => $"Upcoming session in {ReadReminderTimeUntil(tokens)}",
            NotificationEventKey.ExpertPrivateSpeakingCancelled => "A private speaking session has been cancelled",
            NotificationEventKey.ExpertPrivateSpeakingRescheduled => "A private speaking session has been rescheduled",
            NotificationEventKey.ExpertPrivateSpeakingNoShow => "A learner was marked as a no-show",
            NotificationEventKey.ExpertPrivateSpeakingRecordingReady => "Session recording ready for review",
            NotificationEventKey.LearnerPrivateSpeakingRecordingReceived => "We received your session recording",
            NotificationEventKey.AdminPrivateSpeakingBooked => $"Private speaking session booked: {ReadToken(tokens, "tutorName", "tutor")} at {ReadToken(tokens, "sessionTime", "time to be confirmed")}",
            // Wave A3 — class notifications
            NotificationEventKey.LearnerClassEnrollmentConfirmed => $"You're in: {ReadToken(tokens, "classTitle", "your class")} on {ReadToken(tokens, "sessionTime", "the scheduled time")}",
            NotificationEventKey.LearnerClassCancelledByTutor => $"Class cancelled: {ReadToken(tokens, "classTitle", "your class")}",
            NotificationEventKey.LearnerClassCancelledByUser => $"Cancellation confirmed for {ReadToken(tokens, "classTitle", "your class")}",
            NotificationEventKey.LearnerClassWaitlistOpening => $"A seat just opened in {ReadToken(tokens, "classTitle", "your waitlisted class")}",
            NotificationEventKey.LearnerClassFeedbackRequest => $"How was {ReadToken(tokens, "classTitle", "your class")}? Share your feedback",
            NotificationEventKey.TutorClassStarting15Min => $"Heads up: {ReadToken(tokens, "classTitle", "your class")} starts in 15 minutes",
            NotificationEventKey.TutorRecordingReady => $"Recording ready: {ReadToken(tokens, "classTitle", "your class")}",
            NotificationEventKey.TutorFeedbackReceivedDigest => $"You received {ReadToken(tokens, "feedbackCount", "new")} feedback responses today",
            // Candidate access confirmation: the headline / subject are built from the saved catalogue name by the activation service.
            NotificationEventKey.LearnerAccessGranted => ReadToken(tokens, "headline", "Your access is now active"),
            NotificationEventKey.LearnerAccessGrantedEmail => ReadToken(tokens, "subject", "Your Access Is Ready | OET with Dr Ahmed Hesham"),
            NotificationEventKey.LearnerPlacementResultReady => "Your placement test result is ready",
            NotificationEventKey.LearnerWritingResultUpdated => "Your Writing Assessment Score has been updated",
            NotificationEventKey.LearnerReadingResultReleased => "Your Reading result is ready",
            NotificationEventKey.AdminWritingPaperHeldAlert => "A handwritten letter's result is held",
            // The subject is fixed and carries no candidate, letter or crop (owner directive 13 Nov 2026).
            NotificationEventKey.AdminWritingPaperWordReview => "Paper Writing: handwriting word review required",
            // Mock exam reminders: the wording follows the real time left (the reminder set is an admin tunable), never the event name.
            NotificationEventKey.LearnerMockReminder24h or NotificationEventKey.LearnerMockReminder2h or NotificationEventKey.LearnerMockReminder1h
                or NotificationEventKey.LearnerMockReminder30m or NotificationEventKey.LearnerMockReminder15m
                => $"Your mock exam starts in {ReadMinutesUntil(tokens)}",
            NotificationEventKey.ExpertMockReminder24h or NotificationEventKey.ExpertMockReminder2h or NotificationEventKey.ExpertMockReminder1h
                or NotificationEventKey.ExpertMockReminder30m or NotificationEventKey.ExpertMockReminder15m
                => $"A mock exam you are assigned to starts in {ReadMinutesUntil(tokens)}",
            // Learner events whose callers send their own wording use it; the rest state only what happened (owner, 15 Dec 2026).
            NotificationEventKey.LearnerPaymentSucceeded => "Your payment was successful",
            NotificationEventKey.LearnerPaymentFailed => "Your payment did not go through",
            NotificationEventKey.LearnerRenewalComing => "Your subscription renews soon",
            NotificationEventKey.LearnerCreditsLow => "Your review credits are running low",
            NotificationEventKey.LearnerInactiveNudge => "Continue your OET preparation",
            NotificationEventKey.LearnerSubscriptionCancelled => "Your subscription cancellation is confirmed",
            NotificationEventKey.LearnerStreakReminder => ReadToken(tokens, "title", "Keep your study streak going"),
            NotificationEventKey.LearnerDailyStudyReminder => ReadToken(tokens, "title", "Today's plan is ready"),
            NotificationEventKey.LearnerWeakSkillReminder => ReadToken(tokens, "title", "Practise your weak-skill focus today"),
            NotificationEventKey.LearnerClassBookingConfirmed => $"Class booking confirmed: {ReadToken(tokens, "classTitle", "your class")}",
            NotificationEventKey.LearnerLiveClassCancelled => $"Class cancelled: {ReadToken(tokens, "classTitle", "your class")}",
            NotificationEventKey.LearnerLiveClassReminder => $"Upcoming class: {ReadToken(tokens, "classTitle", "your class")}",
            NotificationEventKey.LearnerLiveClassRecordingReady => $"Recording ready: {ReadToken(tokens, "classTitle", "your class")}",
            _ when Entries.TryGetValue(key, out var entry) => entry.AudienceRole == ApplicationUserRoles.Learner
                ? ReadToken(tokens, "title", entry.Label)
                : entry.Label,
            _ => "Notification update"
        };

    public static string BuildBody(NotificationEventKey key, IReadOnlyDictionary<string, string?> tokens)
        => key switch
        {
            NotificationEventKey.LearnerEvaluationCompleted => $"Open the {ReadToken(tokens, "subtest", "practice")} result to review score guidance and next steps.",
            NotificationEventKey.LearnerEvaluationFailed => ReadToken(tokens, "message", "Try again shortly or contact support if the problem continues."),
            NotificationEventKey.LearnerMockReportReady => "Your latest OET mock has finished processing and the full report is available.",
            NotificationEventKey.LearnerMockScheduled => $"Your session is scheduled for {ReadToken(tokens, "scheduledStartAt", "the confirmed time")}. Join from {ReadToken(tokens, "joinUrl", "your speaking room")}. Zoom: {ReadToken(tokens, "zoomJoinUrl", "the room link will appear when ready")}.",
            NotificationEventKey.ExpertSpeakingSessionAssigned => $"A Full Mock Speaking session is scheduled for {ReadToken(tokens, "scheduledStartAt", "the confirmed time")}. Open booking {ReadToken(tokens, "bookingId", string.Empty)} to start the tutor session.",
            NotificationEventKey.LearnerReviewRequested => "We have queued your tutor review request and will notify you when status changes.",
            NotificationEventKey.LearnerReviewCompleted => "Your tutor's feedback is ready. Open your submission to read it.",
            NotificationEventKey.LearnerReviewReworkRequested => ReadToken(tokens, "message", "A reviewer requested another pass before final sign-off."),
            NotificationEventKey.LearnerStudyPlanRegenerated => ReadToken(tokens, "message", "Your latest evaluated work changed the recommended next tasks."),
            NotificationEventKey.LearnerStudyPlanDueReminder => $"The task \"{ReadToken(tokens, "itemTitle", "next task")}\" is due {ReadToken(tokens, "dueLabel", "soon")}.",
            NotificationEventKey.LearnerCompanionReminder => $"{ReadToken(tokens, "itemTitle", "your reminder")}, {ReadToken(tokens, "dueLabel", "as you asked")}. Set by Sami at your request.",
            NotificationEventKey.LearnerCompanionWeeklyProgress => $"{ReadToken(tokens, "summary", "Your week at a glance")}",
            NotificationEventKey.LearnerCompanionPositiveMoment => $"{ReadToken(tokens, "achievement", "A real milestone")}. {ReadToken(tokens, "invite", "")}",
            NotificationEventKey.LearnerReadinessUpdated => ReadToken(tokens, "message", "Your readiness was updated from your latest results."),
            NotificationEventKey.LearnerInvoiceFailed => ReadToken(tokens, "message", "Update billing details to avoid subscription interruption."),
            NotificationEventKey.LearnerSubscriptionChanged => ReadToken(tokens, "message", "A subscription or plan change was recorded on your account."),
            NotificationEventKey.LearnerAccountStatusChanged => ReadToken(tokens, "message", "Your learner account access or status was updated."),
            NotificationEventKey.LearnerFreezeRequested => ReadToken(tokens, "message", "We received your freeze request and will process it shortly."),
            NotificationEventKey.LearnerFreezeApproved => ReadToken(tokens, "message", "Your freeze request was approved and will take effect according to the schedule."),
            NotificationEventKey.LearnerFreezeRejected => ReadToken(tokens, "message", "Your freeze request was rejected by an admin."),
            NotificationEventKey.LearnerFreezeStarted => ReadToken(tokens, "message", "Your freeze is now active. Your paid access is paused and your remaining time is saved; sign-in, settings and support stay available."),
            NotificationEventKey.LearnerFreezeEnded => ReadToken(tokens, "message", "Your subscription has resumed and your paid access is active again. Your remaining time was saved while you were away."),
            NotificationEventKey.ExpertReviewAssigned => $"Review {ReadToken(tokens, "reviewRequestId", string.Empty)} is ready in your expert queue.",
            NotificationEventKey.ExpertReviewClaimed => $"You successfully claimed review {ReadToken(tokens, "reviewRequestId", string.Empty)}.",
            NotificationEventKey.ExpertReviewReleased => $"Review {ReadToken(tokens, "reviewRequestId", string.Empty)} was released back to the shared queue.",
            NotificationEventKey.ExpertReviewReassigned => $"Review {ReadToken(tokens, "reviewRequestId", string.Empty)} was reassigned by admin review ops.",
            NotificationEventKey.ExpertReviewOverdue => $"Review {ReadToken(tokens, "reviewRequestId", string.Empty)} is past its expected turnaround window.",
            NotificationEventKey.ExpertReviewReworkRequested => ReadToken(tokens, "message", "Admin requested a revised expert submission."),
            NotificationEventKey.ExpertCalibrationAvailable => "A new calibration case is available in the expert calibration workspace.",
            NotificationEventKey.ExpertCalibrationResult => ReadToken(tokens, "message", "Open calibration to compare your scoring against the benchmark."),
            NotificationEventKey.ExpertScheduleChanged => ReadToken(tokens, "message", "An availability or assignment window was updated."),
            NotificationEventKey.AdminReviewOpsAction => ReadToken(tokens, "message", "A review-ops action changed queue state or ownership."),
            NotificationEventKey.AdminUserLifecycleAction => ReadToken(tokens, "message", "A user lifecycle action was completed from admin."),
            NotificationEventKey.AdminBillingFailureAlert => ReadToken(tokens, "message", "Failed invoices crossed the configured alert threshold."),
            NotificationEventKey.AdminAiBudgetAlert => ReadToken(tokens, "message", $"AI budget reached {ReadToken(tokens, "thresholdPct", "unknown")}% for {ReadToken(tokens, "scope", "scope")} ({ReadToken(tokens, "periodKey", "period")})."),
            NotificationEventKey.AdminFeatureFlagChanged => ReadToken(tokens, "message", "A feature flag was created, activated, deactivated, or updated."),
            NotificationEventKey.AdminManualPaymentProofSubmitted => ReadToken(tokens, "message", "A learner submitted a payment proof. Verify the funds, then approve or reject it."),
            NotificationEventKey.AdminOnlinePaymentVerified => ReadToken(tokens, "message", "An online payment was confirmed by the payment provider."),
            NotificationEventKey.AdminAiConfigChanged => ReadToken(tokens, "message", "An AI evaluation configuration version was activated or updated."),
            NotificationEventKey.AdminStuckJobAlert => ReadToken(tokens, "message", "Background processing has stalled past the acceptable window."),
            NotificationEventKey.AdminNotificationDeliveryFailureAlert => ReadToken(tokens, "message", "Notification delivery failures crossed the alert threshold."),
            NotificationEventKey.AdminFreezePolicyChanged => ReadToken(tokens, "message", "Freeze policy settings were updated."),
            NotificationEventKey.AdminFreezeLifecycleAction => ReadToken(tokens, "message", "A freeze lifecycle action was processed."),
            NotificationEventKey.AdminSecurityRiskAlert => ReadToken(tokens, "message", "The sign-in risk engine blocked a high-risk attempt."),
            NotificationEventKey.AdminPlacementAlert => ReadToken(tokens, "message", "A placement test launch alert rule fired. Open Admin > Placement."),
            NotificationEventKey.LearnerPrivateSpeakingBooked => $"Your session with {ReadToken(tokens, "tutorName", "your tutor")} is confirmed for {ReadToken(tokens, "sessionTime", "the scheduled time")}. Join from your OET dashboard when the session room opens.",
            NotificationEventKey.LearnerPrivateSpeakingReminder => $"Your private speaking session starts in {ReadReminderTimeUntil(tokens)}. Open your OET dashboard to join the session room.",
            NotificationEventKey.LearnerPrivateSpeakingCancelled => ReadToken(tokens, "message", "Your private speaking session has been cancelled. If you paid, a refund will be processed."),
            NotificationEventKey.LearnerPrivateSpeakingRescheduled => $"Your private speaking session has been rescheduled to {ReadToken(tokens, "sessionTime", "the new time")}.{ReadToken(tokens, "penalty", string.Empty)}",
            NotificationEventKey.LearnerPrivateSpeakingNoShow => ReadToken(tokens, "message", "You were marked as a no-show for your private speaking session. No refund applies."),
            NotificationEventKey.ExpertPrivateSpeakingAssigned => $"A learner has booked a private session for {ReadToken(tokens, "sessionTime", "an upcoming time")}. Check your schedule for details.",
            NotificationEventKey.ExpertPrivateSpeakingReminder => $"Your private speaking session starts in {ReadReminderTimeUntil(tokens)}. Open your OET dashboard to join the session room.",
            NotificationEventKey.ExpertPrivateSpeakingCancelled => ReadToken(tokens, "message", "A private speaking session has been cancelled by the learner or admin."),
            NotificationEventKey.ExpertPrivateSpeakingRescheduled => $"A private speaking session has been rescheduled to {ReadToken(tokens, "sessionTime", "the new time")}.",
            NotificationEventKey.ExpertPrivateSpeakingNoShow => ReadToken(tokens, "message", "A learner was marked as a no-show for a private speaking session."),
            NotificationEventKey.ExpertPrivateSpeakingRecordingReady => "The recording of your live Speaking session has been received and is waiting in your review queue.",
            NotificationEventKey.LearnerPrivateSpeakingRecordingReceived => "The recording of your live Speaking session has been received. Your tutor will review it and your feedback will appear on your session page.",
            NotificationEventKey.AdminPrivateSpeakingBooked => $"Private speaking session booked with {ReadToken(tokens, "tutorName", "a tutor")} at {ReadToken(tokens, "sessionTime", "time to be confirmed")}. Booking ID: {ReadToken(tokens, "bookingId", "unknown")}.",
            // Wave A3 — class notification bodies
            NotificationEventKey.LearnerClassEnrollmentConfirmed => $"Your seat is confirmed in {ReadToken(tokens, "classTitle", "the class")} at {ReadToken(tokens, "sessionTime", "the scheduled time")}. A calendar invite is attached and the Zoom link will become active 30 minutes before the start time.",
            NotificationEventKey.LearnerClassCancelledByTutor => $"{ReadToken(tokens, "classTitle", "Your live class")} on {ReadToken(tokens, "sessionTime", "the scheduled time")} has been cancelled by the tutor. {ReadToken(tokens, "refundMessage", "Any credits charged have been refunded to your wallet.")}",
            NotificationEventKey.LearnerClassCancelledByUser => $"Your cancellation of {ReadToken(tokens, "classTitle", "the class")} on {ReadToken(tokens, "sessionTime", "the scheduled time")} has been processed. {ReadToken(tokens, "refundMessage", "Refund details are reflected on your wallet.")}",
            NotificationEventKey.LearnerClassWaitlistOpening => $"You're next on the waitlist for {ReadToken(tokens, "classTitle", "this class")}. Claim your seat within {ReadToken(tokens, "claimWindow", "60 minutes")} or it will roll to the next learner.",
            NotificationEventKey.LearnerClassFeedbackRequest => $"Thanks for joining {ReadToken(tokens, "classTitle", "the class")}. Tap to share a quick rating and short comment. It helps the tutor and the next learner.",
            NotificationEventKey.TutorClassStarting15Min => $"Your class {ReadToken(tokens, "classTitle", string.Empty)} starts in 15 minutes. Open the host link to join early and check audio.",
            NotificationEventKey.TutorRecordingReady => $"The recording and transcript for {ReadToken(tokens, "classTitle", "your class")} on {ReadToken(tokens, "sessionTime", "the scheduled time")} have finished processing and are available in your tutor workspace.",
            NotificationEventKey.TutorFeedbackReceivedDigest => $"Daily summary: you received {ReadToken(tokens, "feedbackCount", "new")} learner feedback responses across your classes in the last 24 hours.",
            NotificationEventKey.LearnerAccessGranted => ReadToken(tokens, "message", "Your new access has been added to your account and is ready to use."),
            NotificationEventKey.LearnerAccessGrantedEmail => ReadToken(tokens, "message", "Your new access has been added to your account and is ready to use."),
            NotificationEventKey.LearnerPlacementResultReady => "Your responses have been assessed. Open your placement test to see your Indicative CEFR Placement Estimate.",
            NotificationEventKey.LearnerWritingResultUpdated => "We assessed your letter again. Open your result to see your latest score and feedback.",
            NotificationEventKey.LearnerReadingResultReleased => "Your Reading attempt has been marked. Open your result to see your score and review your answers.",
            NotificationEventKey.AdminWritingPaperHeldAlert => ReadToken(tokens, "message", "A handwritten letter's release checks have not finished. Open Admin > Writing > Paper-Based."),
            NotificationEventKey.AdminWritingPaperWordReview => ReadToken(tokens, "words", "1") == "1"
                ? "1 handwriting word could not be settled and needs your decision. Sign in and open the Admin Home to review it. Nothing else in the letter needs checking, and grading continues by itself afterwards."
                : $"{ReadToken(tokens, "words", "A few")} handwriting words could not be settled and need your decision. Sign in and open the Admin Home to review them. Nothing else in the letter needs checking, and grading continues by itself afterwards.",
            NotificationEventKey.LearnerMockReminder24h or NotificationEventKey.LearnerMockReminder2h or NotificationEventKey.LearnerMockReminder1h
                or NotificationEventKey.LearnerMockReminder30m or NotificationEventKey.LearnerMockReminder15m
                => "Check your device and connection, then join from your mock booking when the session opens.",
            NotificationEventKey.ExpertMockReminder24h or NotificationEventKey.ExpertMockReminder2h or NotificationEventKey.ExpertMockReminder1h
                or NotificationEventKey.ExpertMockReminder30m or NotificationEventKey.ExpertMockReminder15m
                => "Open the booking from your schedule to join the session when it opens.",
            NotificationEventKey.LearnerPaymentSucceeded => "We received your payment.",
            NotificationEventKey.LearnerPaymentFailed => ReadToken(tokens, "message", "Your payment could not be processed."),
            NotificationEventKey.LearnerRenewalComing => ReadToken(tokens, "message", "Your subscription renews soon."),
            NotificationEventKey.LearnerCreditsLow => ReadToken(tokens, "message", "Your review credits are running low."),
            NotificationEventKey.LearnerInactiveNudge => ReadToken(tokens, "message", "You have not studied for a few days."),
            NotificationEventKey.LearnerSubscriptionCancelled => ReadToken(tokens, "message", "Your subscription has been cancelled."),
            NotificationEventKey.LearnerStreakReminder => ReadToken(tokens, "message", "You have not studied yet today."),
            NotificationEventKey.LearnerDailyStudyReminder => ReadToken(tokens, "message", "You have tasks on your study plan today."),
            NotificationEventKey.LearnerWeakSkillReminder => ReadToken(tokens, "message", "A task on your plan today targets your weakest area."),
            NotificationEventKey.LearnerClassBookingConfirmed => $"Your place in {ReadToken(tokens, "classTitle", "the class")} on {ReadToken(tokens, "sessionTime", "the scheduled time")} is confirmed.",
            NotificationEventKey.LearnerLiveClassCancelled => $"{ReadToken(tokens, "classTitle", "Your live class")} on {ReadToken(tokens, "sessionTime", "the scheduled time")} has been cancelled.",
            NotificationEventKey.LearnerLiveClassReminder => $"{ReadToken(tokens, "classTitle", "Your live class")} is scheduled for {ReadToken(tokens, "sessionTime", "the scheduled time")}.",
            NotificationEventKey.LearnerLiveClassRecordingReady => $"The recording of {ReadToken(tokens, "classTitle", "your class")} is ready to watch.",
            // A learner never sees the admin description of an event (owner, 15 Dec 2026).
            _ when Entries.TryGetValue(key, out var entry) => entry.AudienceRole == ApplicationUserRoles.Learner
                ? ReadToken(tokens, "message", "There is a new update on your account.")
                : entry.Description,
            _ => "A new notification is available."
        };

    public static string? BuildActionUrl(NotificationEventKey key, IReadOnlyDictionary<string, string?> tokens)
        => key switch
        {
            NotificationEventKey.LearnerEvaluationCompleted => $"/submissions/{ReadToken(tokens, "attemptId", string.Empty)}",
            NotificationEventKey.LearnerEvaluationFailed => $"/submissions/{ReadToken(tokens, "attemptId", string.Empty)}",
            NotificationEventKey.LearnerMockReportReady => $"/mocks/{ReadToken(tokens, "mockAttemptId", string.Empty)}",
            NotificationEventKey.LearnerReviewRequested => $"/submissions/{ReadToken(tokens, "attemptId", string.Empty)}",
            NotificationEventKey.LearnerReviewCompleted => $"/submissions/{ReadToken(tokens, "attemptId", string.Empty)}",
            NotificationEventKey.LearnerReviewReworkRequested => $"/submissions/{ReadToken(tokens, "attemptId", string.Empty)}",
            NotificationEventKey.LearnerStudyPlanRegenerated => "/study-plan",
            NotificationEventKey.LearnerStudyPlanDueReminder => "/study-plan",
            NotificationEventKey.LearnerStreakReminder => "/dashboard",
            NotificationEventKey.LearnerCompanionReminder => "/dashboard",
            NotificationEventKey.LearnerCompanionWeeklyProgress => "/study-plan",
            NotificationEventKey.LearnerCompanionPositiveMoment => "/achievements",
            NotificationEventKey.LearnerReadinessUpdated => "/readiness",
            NotificationEventKey.LearnerInvoiceFailed => "/billing",
            NotificationEventKey.LearnerSubscriptionChanged => "/billing",
            NotificationEventKey.LearnerAccountStatusChanged => "/settings",
            NotificationEventKey.LearnerFreezeRequested => "/freeze",
            NotificationEventKey.LearnerFreezeApproved => "/freeze",
            NotificationEventKey.LearnerFreezeRejected => "/freeze",
            NotificationEventKey.LearnerFreezeStarted => "/freeze",
            NotificationEventKey.LearnerFreezeEnded => "/freeze",
            NotificationEventKey.ExpertReviewAssigned => $"/expert/review/{ReadToken(tokens, "reviewRequestId", string.Empty)}",
            NotificationEventKey.ExpertReviewClaimed => $"/expert/review/{ReadToken(tokens, "reviewRequestId", string.Empty)}",
            NotificationEventKey.ExpertReviewReleased => "/expert/queue",
            NotificationEventKey.ExpertReviewReassigned => $"/expert/review/{ReadToken(tokens, "reviewRequestId", string.Empty)}",
            NotificationEventKey.ExpertReviewOverdue => $"/expert/review/{ReadToken(tokens, "reviewRequestId", string.Empty)}",
            NotificationEventKey.ExpertReviewReworkRequested => $"/expert/review/{ReadToken(tokens, "reviewRequestId", string.Empty)}",
            NotificationEventKey.ExpertCalibrationAvailable => "/expert/calibration",
            NotificationEventKey.ExpertCalibrationResult => "/expert/calibration",
            NotificationEventKey.ExpertScheduleChanged => "/expert/schedule",
            NotificationEventKey.AdminReviewOpsAction => "/admin/review-ops",
            NotificationEventKey.AdminUserLifecycleAction => "/admin/users",
            NotificationEventKey.AdminBillingFailureAlert => "/admin/billing",
            NotificationEventKey.AdminAiBudgetAlert => "/admin/ai-usage",
            NotificationEventKey.AdminFeatureFlagChanged => "/admin/flags",
            NotificationEventKey.AdminAiConfigChanged => "/admin/ai-config",
            NotificationEventKey.AdminStuckJobAlert => "/admin/review-ops",
            NotificationEventKey.AdminNotificationDeliveryFailureAlert => "/admin/notifications",
            NotificationEventKey.AdminManualPaymentProofSubmitted => "/admin/billing/orders?view=orders&tab=proofs",
            NotificationEventKey.AdminOnlinePaymentVerified => $"/admin/billing/orders?view=orders&tab=orders&q={Uri.EscapeDataString(ReadToken(tokens, "orderId", string.Empty))}",
            NotificationEventKey.AdminFreezePolicyChanged => "/admin/freeze",
            NotificationEventKey.AdminFreezeLifecycleAction => "/admin/freeze",
            NotificationEventKey.AdminSecurityRiskAlert => "/admin/security",
            NotificationEventKey.AdminPlacementAlert => "/admin/placement",
            NotificationEventKey.LearnerPrivateSpeakingBooked => "/private-speaking",
            NotificationEventKey.LearnerPrivateSpeakingReminder => "/private-speaking",
            NotificationEventKey.LearnerPrivateSpeakingCancelled => "/private-speaking",
            NotificationEventKey.LearnerPrivateSpeakingRescheduled => "/private-speaking",
            NotificationEventKey.LearnerPrivateSpeakingNoShow => "/private-speaking",
            NotificationEventKey.LearnerClassBookingConfirmed => $"/classes/{ReadToken(tokens, "classId", string.Empty)}",
            NotificationEventKey.LearnerLiveClassReminder => $"/classes/{ReadToken(tokens, "classId", string.Empty)}/sessions/{ReadToken(tokens, "sessionId", string.Empty)}/join",
            NotificationEventKey.LearnerLiveClassRecordingReady => $"/me/classes/recordings/{ReadToken(tokens, "sessionId", string.Empty)}",
            NotificationEventKey.LearnerLiveClassCancelled => "/me/classes/upcoming",
            NotificationEventKey.ExpertPrivateSpeakingAssigned => "/expert/private-speaking",
            NotificationEventKey.ExpertPrivateSpeakingReminder => "/expert/private-speaking",
            NotificationEventKey.ExpertPrivateSpeakingCancelled => "/expert/private-speaking",
            NotificationEventKey.ExpertPrivateSpeakingRescheduled => "/expert/private-speaking",
            NotificationEventKey.ExpertPrivateSpeakingNoShow => "/expert/private-speaking",
            NotificationEventKey.ExpertPrivateSpeakingRecordingReady => "/expert/speaking/queue",
            NotificationEventKey.LearnerPrivateSpeakingRecordingReceived => $"/speaking/sessions/{ReadToken(tokens, "sessionId", string.Empty)}/results",
            NotificationEventKey.AdminPrivateSpeakingBooked => "/admin/private-speaking",
            // Wave A3 — class notification action URLs
            NotificationEventKey.LearnerClassEnrollmentConfirmed => $"/classes/{ReadToken(tokens, "classId", string.Empty)}/sessions/{ReadToken(tokens, "sessionId", string.Empty)}/join",
            NotificationEventKey.LearnerClassCancelledByTutor => "/me/classes/upcoming",
            NotificationEventKey.LearnerClassCancelledByUser => "/me/classes/upcoming",
            NotificationEventKey.LearnerClassWaitlistOpening => $"/classes/{ReadToken(tokens, "classId", string.Empty)}",
            NotificationEventKey.LearnerClassFeedbackRequest => $"/me/classes/{ReadToken(tokens, "sessionId", string.Empty)}/feedback",
            NotificationEventKey.TutorClassStarting15Min => "/expert/live-classes",
            NotificationEventKey.TutorRecordingReady => "/expert/live-classes",
            NotificationEventKey.TutorFeedbackReceivedDigest => "/expert/live-classes",
            // The destination is an entitlement-checked route chosen by the activation service for the real product type.
            NotificationEventKey.LearnerAccessGranted => ReadToken(tokens, "actionPath", "/dashboard"),
            NotificationEventKey.LearnerAccessGrantedEmail => "/dashboard",
            NotificationEventKey.LearnerPlacementResultReady => ReadToken(tokens, "actionPath", "/placement-test/history"),
            NotificationEventKey.LearnerWritingResultUpdated => $"/writing/submissions/{ReadToken(tokens, "submissionId", string.Empty)}/results",
            NotificationEventKey.LearnerReadingResultReleased => $"/reading/paper/{ReadToken(tokens, "paperId", string.Empty)}/results?attemptId={ReadToken(tokens, "attemptId", string.Empty)}",
            NotificationEventKey.LearnerWritingPaperCheckTranscript => $"/writing/paper/status/{ReadToken(tokens, "attemptId", string.Empty)}",
            NotificationEventKey.AdminWritingPaperHeldAlert => "/admin/writing/paper",
            NotificationEventKey.AdminWritingPaperWordReview => $"/admin/writing/paper/word-review?attempt={ReadToken(tokens, "attemptId", string.Empty)}",
            _ => BuildFallbackActionUrl(key)
        };

    public static string BuildActionLabel(NotificationEventKey key)
        => key switch
        {
            NotificationEventKey.LearnerEvaluationCompleted
                or NotificationEventKey.LearnerEvaluationFailed
                or NotificationEventKey.LearnerReviewRequested
                or NotificationEventKey.LearnerReviewCompleted
                or NotificationEventKey.LearnerReviewReworkRequested
                or NotificationEventKey.LearnerWritingResultUpdated
                or NotificationEventKey.LearnerReadingResultReleased
                or NotificationEventKey.LearnerPlacementResultReady
                or NotificationEventKey.LearnerPrivateSpeakingRecordingReceived => "View result",
            NotificationEventKey.LearnerMockReportReady => "View report",
            NotificationEventKey.LearnerWritingPaperCheckTranscript => "Check transcript",
            NotificationEventKey.LearnerStudyPlanRegenerated
                or NotificationEventKey.LearnerStudyPlanDueReminder
                or NotificationEventKey.LearnerCompanionWeeklyProgress => "Open study plan",
            NotificationEventKey.LearnerStreakReminder
                or NotificationEventKey.LearnerCompanionReminder
                or NotificationEventKey.LearnerAccessGranted
                or NotificationEventKey.LearnerAccessGrantedEmail => "Open dashboard",
            NotificationEventKey.LearnerCompanionPositiveMoment => "View achievements",
            NotificationEventKey.LearnerReadinessUpdated => "View readiness",
            NotificationEventKey.LearnerInvoiceFailed
                or NotificationEventKey.LearnerSubscriptionChanged
                or NotificationEventKey.LearnerPaymentSucceeded
                or NotificationEventKey.LearnerPaymentFailed
                or NotificationEventKey.LearnerRenewalComing
                or NotificationEventKey.LearnerSubscriptionCancelled => "View billing",
            NotificationEventKey.LearnerAccountStatusChanged => "Open settings",
            NotificationEventKey.LearnerFreezeRequested
                or NotificationEventKey.LearnerFreezeApproved
                or NotificationEventKey.LearnerFreezeRejected
                or NotificationEventKey.LearnerFreezeStarted
                or NotificationEventKey.LearnerFreezeEnded => "View freeze status",
            NotificationEventKey.LearnerPrivateSpeakingBooked
                or NotificationEventKey.LearnerPrivateSpeakingReminder
                or NotificationEventKey.LearnerPrivateSpeakingCancelled
                or NotificationEventKey.LearnerPrivateSpeakingRescheduled
                or NotificationEventKey.LearnerPrivateSpeakingNoShow
                or NotificationEventKey.ExpertPrivateSpeakingAssigned
                or NotificationEventKey.ExpertPrivateSpeakingReminder
                or NotificationEventKey.ExpertPrivateSpeakingCancelled
                or NotificationEventKey.ExpertPrivateSpeakingRescheduled
                or NotificationEventKey.ExpertPrivateSpeakingNoShow => "View booking",
            NotificationEventKey.LearnerMockScheduled
                or NotificationEventKey.LearnerMockReminder24h
                or NotificationEventKey.LearnerMockReminder2h
                or NotificationEventKey.LearnerMockReminder1h
                or NotificationEventKey.LearnerMockReminder30m
                or NotificationEventKey.LearnerMockReminder15m
                or NotificationEventKey.ExpertSpeakingSessionAssigned
                or NotificationEventKey.ExpertMockReminder24h
                or NotificationEventKey.ExpertMockReminder2h
                or NotificationEventKey.ExpertMockReminder1h
                or NotificationEventKey.ExpertMockReminder30m
                or NotificationEventKey.ExpertMockReminder15m => "Open speaking room",
            NotificationEventKey.LearnerClassBookingConfirmed
                or NotificationEventKey.LearnerLiveClassReminder
                or NotificationEventKey.LearnerClassEnrollmentConfirmed => "Open class",
            NotificationEventKey.LearnerLiveClassRecordingReady => "Watch recording",
            NotificationEventKey.LearnerLiveClassCancelled
                or NotificationEventKey.LearnerClassCancelledByTutor
                or NotificationEventKey.LearnerClassCancelledByUser => "View classes",
            NotificationEventKey.LearnerClassWaitlistOpening => "View class",
            NotificationEventKey.LearnerClassFeedbackRequest => "Share feedback",
            NotificationEventKey.TutorClassStarting15Min
                or NotificationEventKey.TutorRecordingReady
                or NotificationEventKey.TutorFeedbackReceivedDigest => "Open live classes",
            NotificationEventKey.ExpertReviewAssigned
                or NotificationEventKey.ExpertReviewClaimed
                or NotificationEventKey.ExpertReviewReassigned
                or NotificationEventKey.ExpertReviewOverdue
                or NotificationEventKey.ExpertReviewReworkRequested => "Open review",
            NotificationEventKey.ExpertReviewReleased
                or NotificationEventKey.ExpertPrivateSpeakingRecordingReady => "Open review queue",
            NotificationEventKey.ExpertCalibrationAvailable
                or NotificationEventKey.ExpertCalibrationResult => "Open calibration",
            NotificationEventKey.ExpertScheduleChanged => "View schedule",
            NotificationEventKey.AdminManualPaymentProofSubmitted
                or NotificationEventKey.AdminOnlinePaymentVerified
                or NotificationEventKey.AdminBillingFailureAlert => "Open billing",
            NotificationEventKey.AdminWritingPaperWordReview => "Open word review",
            NotificationEventKey.AdminWritingPaperHeldAlert => "Open paper Writing",
            NotificationEventKey.AdminReviewOpsAction
                or NotificationEventKey.AdminStuckJobAlert => "Open review ops",
            NotificationEventKey.AdminUserLifecycleAction => "Open users",
            NotificationEventKey.AdminAiBudgetAlert => "Open AI usage",
            NotificationEventKey.AdminFeatureFlagChanged => "Open flags",
            NotificationEventKey.AdminAiConfigChanged => "Open AI config",
            NotificationEventKey.AdminNotificationDeliveryFailureAlert => "Open notifications",
            NotificationEventKey.AdminFreezePolicyChanged
                or NotificationEventKey.AdminFreezeLifecycleAction => "Open freeze settings",
            NotificationEventKey.AdminSecurityRiskAlert => "Open security",
            NotificationEventKey.AdminPlacementAlert => "Open placement",
            NotificationEventKey.AdminPrivateSpeakingBooked => "Open bookings",
            _ => "View details"
        };

    private static IReadOnlyCollection<NotificationCatalogEntry> BuildEntries()
    {
        // Candidate groups (NotificationGroups): the built-in channel defaults below are the group defaults too. Study motivation
        // & streaks keep the defaults they always had, so a learner who never chose keeps their study reminders (owner, 3 Nov
        // 2026). Offers & promotions events are off for everyone who has never opted in (2 Nov 2026). A stored per-event choice
        // always wins, so nobody loses an explicit opt-in or opt-out. The three Sami events keep their own defaults.
        return
        [
            new(NotificationEventKey.LearnerEvaluationCompleted, ApplicationUserRoles.Learner, "results", "Evaluation Completed", "Notify learners when an AI evaluation completes successfully.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerEvaluationFailed, ApplicationUserRoles.Learner, "results", "Evaluation Failed", "Notify learners when an AI evaluation cannot complete.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockReportReady, ApplicationUserRoles.Learner, "results", "Mock Report Ready", "Notify learners when a mock report is generated.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerReviewRequested, ApplicationUserRoles.Learner, "reviews", "Review Requested", "Acknowledge tutor review submission requests.", NotificationSeverity.Info, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerReviewCompleted, ApplicationUserRoles.Learner, "reviews", "Review Completed", "Notify learners when tutor feedback is published.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerReviewReworkRequested, ApplicationUserRoles.Learner, "reviews", "Review Rework Requested", "Notify learners when a review requires follow-up work.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerStudyPlanRegenerated, ApplicationUserRoles.Learner, "study_plan", "Study Plan Regenerated", "Notify learners when the study plan is refreshed.", NotificationSeverity.Info, new(true, false, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerStudyPlanDueReminder, ApplicationUserRoles.Learner, "reminders", "Study Plan Reminder", "Remind learners about due study plan items.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerCompanionReminder, ApplicationUserRoles.Learner, "reminders", "Sami Reminder", "A reminder Sami set at the learner's request.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.LearnerCompanionWeeklyProgress, ApplicationUserRoles.Learner, "progress", "Weekly Progress Summary", "The learner's consented weekly study-progress summary.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.LearnerCompanionPositiveMoment, ApplicationUserRoles.Learner, "progress", "Positive Moment", "A consented prompt after a genuinely qualifying positive event.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.LearnerReadinessUpdated, ApplicationUserRoles.Learner, "readiness", "Readiness Updated", "Notify learners when readiness metrics change.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerInvoiceFailed, ApplicationUserRoles.Learner, "billing", "Invoice Failed", "Notify learners when a billing attempt fails.", NotificationSeverity.Critical, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSubscriptionChanged, ApplicationUserRoles.Learner, "billing", "Subscription Changed", "Notify learners when a subscription changes.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerAccountStatusChanged, ApplicationUserRoles.Learner, "account", "Account Status Changed", "Notify learners when their account status changes.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerFreezeRequested, ApplicationUserRoles.Learner, "freeze", "Freeze Requested", "Notify learners when a freeze request is submitted.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerFreezeApproved, ApplicationUserRoles.Learner, "freeze", "Freeze Approved", "Notify learners when a freeze request is approved.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerFreezeRejected, ApplicationUserRoles.Learner, "freeze", "Freeze Rejected", "Notify learners when a freeze request is rejected.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerFreezeStarted, ApplicationUserRoles.Learner, "freeze", "Freeze Started", "Notify learners when an approved freeze becomes active.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerFreezeEnded, ApplicationUserRoles.Learner, "freeze", "Freeze Ended", "Notify learners when a freeze finishes or is ended early.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertReviewAssigned, ApplicationUserRoles.Expert, "review_ops", "Review Assigned", "Notify experts when a review is assigned.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertReviewClaimed, ApplicationUserRoles.Expert, "review_ops", "Review Claimed", "Confirm claim actions in the expert queue.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.ExpertReviewReleased, ApplicationUserRoles.Expert, "review_ops", "Review Released", "Confirm release actions in the expert queue.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.ExpertReviewReassigned, ApplicationUserRoles.Expert, "review_ops", "Review Reassigned", "Notify experts when admin reassigns work.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertReviewOverdue, ApplicationUserRoles.Expert, "review_ops", "Review Overdue", "Notify experts when queue items become overdue.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.ExpertReviewReworkRequested, ApplicationUserRoles.Expert, "review_ops", "Expert Rework Requested", "Notify experts when an admin requests rework.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertCalibrationAvailable, ApplicationUserRoles.Expert, "calibration", "Calibration Available", "Notify experts when new calibration work is available.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertCalibrationResult, ApplicationUserRoles.Expert, "calibration", "Calibration Result", "Notify experts when calibration scoring is published.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertScheduleChanged, ApplicationUserRoles.Expert, "schedule", "Schedule Changed", "Notify experts when availability or assignment windows shift.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminReviewOpsAction, ApplicationUserRoles.Admin, "operations", "Review Ops Action", "Operational admin updates for review assignment and requeue activity.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.AdminUserLifecycleAction, ApplicationUserRoles.Admin, "operations", "User Lifecycle Action", "Operational admin updates for invites, suspension, restore, delete, and password reset.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.AdminBillingFailureAlert, ApplicationUserRoles.Admin, "operations", "Billing Failure Alert", "Notify admins when billing failures need intervention.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminAiBudgetAlert, ApplicationUserRoles.Admin, "operations", "AI Budget Alert", "Notify admins when AI provider budget thresholds are reached. Separate from billing/invoice failures.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminFeatureFlagChanged, ApplicationUserRoles.Admin, "operations", "Feature Flag Changed", "Notify admins when feature flag configuration changes.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.AdminAiConfigChanged, ApplicationUserRoles.Admin, "operations", "AI Config Changed", "Notify admins when AI config changes.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.AdminStuckJobAlert, ApplicationUserRoles.Admin, "operations", "Stuck Job Alert", "Notify admins when background jobs are stuck.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminNotificationDeliveryFailureAlert, ApplicationUserRoles.Admin, "operations", "Notification Delivery Failure Alert", "Notify admins when notification delivery failures cross alert thresholds.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminFreezePolicyChanged, ApplicationUserRoles.Admin, "operations", "Freeze Policy Changed", "Notify admins when freeze policy settings are updated.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.AdminManualPaymentProofSubmitted, ApplicationUserRoles.Admin, "operations", "Payment Proof Submitted", "Notify admins when a learner submits a manual payment proof (bank transfer, InstaPay, Vodafone Cash), with every purchased item and the total, so the funds can be verified before access is activated.", NotificationSeverity.Warning, new(true, false, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminOnlinePaymentVerified, ApplicationUserRoles.Admin, "operations", "Online Payment Verified", "Notify admins in the Admin Panel when an online gateway (Whop, Fawaterak) confirms a payment, with the order, customer, package, amount, method, source and status. The support-inbox e-mail and the admin WhatsApp message are sent by the payment alerts; this one is in-app only and never e-mails the admins.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.AdminFreezeLifecycleAction, ApplicationUserRoles.Admin, "operations", "Freeze Lifecycle Action", "Notify admins when freeze requests are approved, rejected, started, ended, or force-ended.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),
            new(NotificationEventKey.AdminPlacementAlert, ApplicationUserRoles.Admin, "operations", "Placement Test Alert", "Alert admins when a placement test launch rule fires (not ready, server errors, refused recordings, assessments not finishing).", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminSecurityRiskAlert, ApplicationUserRoles.Admin, "operations", "Security Risk Alert", "Notify admins when the sign-in risk engine blocks a high-risk attempt (Security spec §3.3).", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),

            // Private Speaking Session notifications
            new(NotificationEventKey.LearnerPrivateSpeakingBooked, ApplicationUserRoles.Learner, "private_speaking", "Session Booked", "Notify learners when a private speaking session is booked.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPrivateSpeakingReminder, ApplicationUserRoles.Learner, "private_speaking", "Session Reminder", "Remind learners about upcoming private speaking sessions.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPrivateSpeakingCancelled, ApplicationUserRoles.Learner, "private_speaking", "Session Cancelled", "Notify learners when a private speaking session is cancelled.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertPrivateSpeakingAssigned, ApplicationUserRoles.Expert, "private_speaking", "Session Assigned", "Notify experts when a learner books a private speaking session.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertPrivateSpeakingReminder, ApplicationUserRoles.Expert, "private_speaking", "Session Reminder", "Remind experts about upcoming private speaking sessions.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertPrivateSpeakingCancelled, ApplicationUserRoles.Expert, "private_speaking", "Session Cancelled", "Notify experts when a private speaking session is cancelled.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPrivateSpeakingRescheduled, ApplicationUserRoles.Learner, "private_speaking", "Session Rescheduled", "Confirm to learners when a private speaking session is rescheduled.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertPrivateSpeakingRescheduled, ApplicationUserRoles.Expert, "private_speaking", "Session Rescheduled", "Notify experts when a private speaking session is rescheduled.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPrivateSpeakingNoShow, ApplicationUserRoles.Learner, "private_speaking", "Session No-Show", "Notify learners when they are marked as a no-show for a private speaking session.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertPrivateSpeakingNoShow, ApplicationUserRoles.Expert, "private_speaking", "Session No-Show", "Notify experts when a learner is marked as a no-show for a private speaking session.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertPrivateSpeakingRecordingReady, ApplicationUserRoles.Expert, "private_speaking", "Recording Ready for Review", "Notify experts when a live tutor session recording is received and waiting for review.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPrivateSpeakingRecordingReceived, ApplicationUserRoles.Learner, "private_speaking", "Session Recording Received", "Tell learners their live tutor session recording was received and is going to review.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminPrivateSpeakingBooked, ApplicationUserRoles.Admin, "operations", "Private Speaking Booked", "Notify admins when a private speaking session is booked.", NotificationSeverity.Info, new(true, false, false, NotificationEmailMode.Off)),

            // Expanded OET lifecycle catalog
            new(NotificationEventKey.LearnerAccountCreated, ApplicationUserRoles.Learner, "account", "Account Created", "Confirm account creation and point learners to onboarding.", NotificationSeverity.Success, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerEmailVerificationRequested, ApplicationUserRoles.Learner, "account", "Email Verification", "Ask learners to verify their email address.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPasswordResetRequested, ApplicationUserRoles.Learner, "security", "Password Reset Requested", "Notify learners when a password reset is requested.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerClassBookingConfirmed, ApplicationUserRoles.Learner, "lessons", "Class Booking Confirmed", "Confirm class or lesson bookings for learners.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerLiveClassCancelled, ApplicationUserRoles.Learner, "live_classes", "Live Class Cancelled", "Notify learners when a reserved live class is cancelled.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerLiveClassReminder, ApplicationUserRoles.Learner, "live_classes", "Live Class Reminder", "Remind learners before a reserved live class starts.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerLiveClassRecordingReady, ApplicationUserRoles.Learner, "live_classes", "Live Class Recording Ready", "Notify learners when a live-class replay and notes are available.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertLiveClassAssigned, ApplicationUserRoles.Expert, "live_classes", "Live Class Assigned", "Notify experts when they are assigned to a live class.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertLiveClassReminder, ApplicationUserRoles.Expert, "live_classes", "Live Class Reminder", "Remind experts before an assigned live class starts.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminLiveClassSessionAlert, ApplicationUserRoles.Admin, "operations", "Live Class Session Alert", "Notify admins about live-class session failures, cancellations, and webhook issues.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockSubmitted, ApplicationUserRoles.Learner, "mocks", "Mock Submitted", "Confirm mock submission and processing status.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerInvoiceGenerated, ApplicationUserRoles.Learner, "billing", "Invoice Generated", "Notify learners when a new invoice is generated.", NotificationSeverity.Info, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerDailyStudyReminder, ApplicationUserRoles.Learner, "reminders", "Daily Study Reminder", "Prompt learners to return to their daily OET study tasks.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerMissedLesson, ApplicationUserRoles.Learner, "lessons", "Missed Lesson", "Notify learners after a missed lesson and route them to recovery steps.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWeakSkillReminder, ApplicationUserRoles.Learner, "learning", "Weak Skill Reminder", "Nudge learners to practice weak OET skill areas.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerHomeworkDue, ApplicationUserRoles.Learner, "lessons", "Homework Due", "Remind learners about homework due dates.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerLessonUnlocked, ApplicationUserRoles.Learner, "lessons", "Lesson Unlocked", "Notify learners when a new lesson is available.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerStreakReminder, ApplicationUserRoles.Learner, "engagement", "Streak Reminder", "Encourage learners to keep their study streak active.", NotificationSeverity.Info, new(true, false, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerMockScheduled, ApplicationUserRoles.Learner, "mocks", "Mock Scheduled", "Confirm scheduled mock exams.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockReminder24h, ApplicationUserRoles.Learner, "mocks", "Mock Reminder 24h", "Remind learners twenty-four hours before a mock exam.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockReminder2h, ApplicationUserRoles.Learner, "mocks", "Mock Reminder 2h", "Remind learners two hours before a mock exam.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockReminder30m, ApplicationUserRoles.Learner, "mocks", "Mock Reminder 30m", "Remind learners thirty minutes before a mock exam.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertMockReminder24h, ApplicationUserRoles.Expert, "mocks", "Mock Reminder 24h", "Remind assigned experts twenty-four hours before a mock exam.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertMockReminder2h, ApplicationUserRoles.Expert, "mocks", "Mock Reminder 2h", "Remind assigned experts two hours before a mock exam.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertMockReminder30m, ApplicationUserRoles.Expert, "mocks", "Mock Reminder 30m", "Remind assigned experts thirty minutes before a mock exam.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockReminder1h, ApplicationUserRoles.Learner, "mocks", "Mock Reminder 1h", "Remind learners approximately one hour before a mock exam.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertMockReminder1h, ApplicationUserRoles.Expert, "mocks", "Mock Reminder 1h", "Remind assigned experts approximately one hour before a mock exam.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockReminder15m, ApplicationUserRoles.Learner, "mocks", "Mock Reminder 15m", "Remind learners fifteen minutes before a mock exam.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertMockReminder15m, ApplicationUserRoles.Expert, "mocks", "Mock Reminder 15m", "Remind assigned experts fifteen minutes before a mock exam.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockTechnicalCheck, ApplicationUserRoles.Learner, "mocks", "Mock Technical Check", "Prompt learners to complete technical checks before a mock exam.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockStarted, ApplicationUserRoles.Learner, "mocks", "Mock Started", "Notify learners when a mock attempt starts or becomes available.", NotificationSeverity.Info, new(true, false, true, NotificationEmailMode.Off)),
            new(NotificationEventKey.LearnerMockIncomplete, ApplicationUserRoles.Learner, "mocks", "Mock Incomplete", "Notify learners when a mock attempt remains incomplete.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockAutoScoreReady, ApplicationUserRoles.Learner, "results", "Mock Auto Score Ready", "Notify learners when automated mock scores are ready.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockTeacherFeedbackReady, ApplicationUserRoles.Learner, "results", "Mock Teacher Feedback Ready", "Notify learners when teacher feedback for a mock is ready.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerMockRetakeRecommended, ApplicationUserRoles.Learner, "mocks", "Mock Retake Recommended", "Recommend a mock retake when the platform detects a useful practice opportunity.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerSpeakingBooked, ApplicationUserRoles.Learner, "speaking", "Speaking Booked", "Confirm speaking session bookings.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSpeakingReminder24h, ApplicationUserRoles.Learner, "speaking", "Speaking Reminder 24h", "Remind learners twenty-four hours before speaking sessions.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSpeakingReminder30m, ApplicationUserRoles.Learner, "speaking", "Speaking Reminder 30m", "Remind learners thirty minutes before speaking sessions.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSpeakingTutorJoined, ApplicationUserRoles.Learner, "speaking", "Tutor Joined", "Notify learners when the speaking tutor joins.", NotificationSeverity.Info, new(true, false, true, NotificationEmailMode.Off)),
            new(NotificationEventKey.LearnerSpeakingStudentLate, ApplicationUserRoles.Learner, "speaking", "Speaking Session Late", "Nudge learners who are late for speaking sessions.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSpeakingRecordingReady, ApplicationUserRoles.Learner, "speaking", "Speaking Recording Ready", "Notify learners when a speaking recording is ready.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSpeakingFeedbackReady, ApplicationUserRoles.Learner, "speaking", "Speaking Feedback Ready", "Notify learners when speaking feedback is ready.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSpeakingRescheduleNeeded, ApplicationUserRoles.Learner, "speaking", "Speaking Reschedule Needed", "Notify learners when a speaking session must be rescheduled.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertSpeakingSessionAssigned, ApplicationUserRoles.Expert, "speaking", "Speaking Session Assigned", "Notify experts when a speaking session is assigned.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertSpeakingStudentNoShow, ApplicationUserRoles.Expert, "speaking", "Student No-Show", "Notify experts when a speaking learner is marked no-show.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertSpeakingFeedbackOverdue, ApplicationUserRoles.Expert, "speaking", "Speaking Feedback Overdue", "Notify experts when speaking feedback is overdue.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.AdminSpeakingNoShowAlert, ApplicationUserRoles.Admin, "operations", "Speaking No-Show Alert", "Alert admins about speaking no-shows that may need intervention.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminSpeakingOverdueFeedbackAlert, ApplicationUserRoles.Admin, "operations", "Speaking Feedback Overdue", "Alert admins when speaking feedback is overdue.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingAssigned, ApplicationUserRoles.Learner, "writing", "Writing Assigned", "Notify learners when a writing task is assigned.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingDeadlineReminder, ApplicationUserRoles.Learner, "writing", "Writing Deadline Reminder", "Remind learners about writing task deadlines.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingSubmitted, ApplicationUserRoles.Learner, "writing", "Writing Submitted", "Confirm learner writing submissions.", NotificationSeverity.Success, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingTeacherAssigned, ApplicationUserRoles.Learner, "writing", "Writing Teacher Assigned", "Notify learners when a writing review teacher is assigned.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingFeedbackReady, ApplicationUserRoles.Learner, "writing", "Writing Feedback Ready", "Notify learners when writing feedback is ready.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingRewriteRequested, ApplicationUserRoles.Learner, "writing", "Writing Rewrite Requested", "Notify learners when a writing rewrite is requested.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingRewriteOverdue, ApplicationUserRoles.Learner, "writing", "Writing Rewrite Overdue", "Remind learners when a requested writing rewrite is overdue.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertWritingAssigned, ApplicationUserRoles.Expert, "writing", "Writing Assigned", "Notify experts when writing feedback work is assigned.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.ExpertWritingFeedbackOverdue, ApplicationUserRoles.Expert, "writing", "Writing Feedback Overdue", "Notify experts when writing feedback is overdue.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.AdminWritingOverdueEscalation, ApplicationUserRoles.Admin, "operations", "Writing Overdue Escalation", "Alert admins when writing feedback or rewrites are overdue.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerTrialStarted, ApplicationUserRoles.Learner, "billing", "Trial Started", "Notify learners when a trial starts.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerTrialEnding, ApplicationUserRoles.Learner, "billing", "Trial Ending", "Remind learners when a trial is ending soon.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerTrialExpired, ApplicationUserRoles.Learner, "billing", "Trial Expired", "Notify learners when a trial expires.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPaymentSucceeded, ApplicationUserRoles.Learner, "billing", "Payment Succeeded", "Confirm successful learner payments.", NotificationSeverity.Success, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerPaymentFailed, ApplicationUserRoles.Learner, "billing", "Payment Failed", "Notify learners when payment fails and action is needed.", NotificationSeverity.Critical, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerRenewalComing, ApplicationUserRoles.Learner, "billing", "Renewal Coming", "Remind learners before subscription renewal.", NotificationSeverity.Info, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerSubscriptionCancelled, ApplicationUserRoles.Learner, "billing", "Subscription Cancelled", "Notify learners when a subscription is cancelled.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerCouponApplied, ApplicationUserRoles.Learner, "billing", "Coupon Applied", "Confirm coupon application.", NotificationSeverity.Success, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerCreditsLow, ApplicationUserRoles.Learner, "billing", "Credits Low", "Notify learners when credits are running low.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerCreditsExpiring, ApplicationUserRoles.Learner, "billing", "Credits Expiring", "Notify learners when credits will expire soon.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerRefundProcessed, ApplicationUserRoles.Learner, "billing", "Refund Processed", "Notify learners when a refund is processed.", NotificationSeverity.Info, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerTrialConversionNudge, ApplicationUserRoles.Learner, "marketing", "Trial Conversion Nudge", "Encourage trial learners to choose a plan when consent allows marketing contact.", NotificationSeverity.Info, new(false, false, false, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerAbandonedCheckout, ApplicationUserRoles.Learner, "marketing", "Abandoned Checkout", "Recover learners who leave checkout before payment.", NotificationSeverity.Info, new(false, false, false, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerInactiveNudge, ApplicationUserRoles.Learner, "engagement", "Inactive Learner Nudge", "Encourage inactive learners to return to study.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerExamUrgencyReminder, ApplicationUserRoles.Learner, "engagement", "Exam Urgency Reminder", "Remind learners about upcoming exam urgency and study focus.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerWinBack, ApplicationUserRoles.Learner, "marketing", "Win-Back", "Invite inactive or churned learners back when consent allows marketing contact.", NotificationSeverity.Info, new(false, false, false, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.LearnerCourseLaunch, ApplicationUserRoles.Learner, "marketing", "Course Launch", "Notify opted-in learners about new course launches.", NotificationSeverity.Info, new(false, false, false, NotificationEmailMode.DailyDigest)),
            new(NotificationEventKey.AdminSuspiciousActivityAlert, ApplicationUserRoles.Admin, "security", "Suspicious Activity Alert", "Alert admins about suspicious account activity.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminProviderOutageAlert, ApplicationUserRoles.Admin, "operations", "Provider Outage Alert", "Alert admins when an external provider appears unavailable.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminOverdueFeedbackSpikeAlert, ApplicationUserRoles.Admin, "operations", "Overdue Feedback Spike", "Alert admins when overdue feedback crosses configured thresholds.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminFailedPaymentSpikeAlert, ApplicationUserRoles.Admin, "operations", "Failed Payment Spike", "Alert admins when failed payments spike.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminCouponAbuseAlert, ApplicationUserRoles.Admin, "security", "Coupon Abuse Alert", "Alert admins about suspicious coupon activity.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminContentFlaggedAlert, ApplicationUserRoles.Admin, "operations", "Content Flagged", "Alert admins when content is flagged for review.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),

            // Wave A3 — class notifications + reminder scheduling.
            // EmailMode "Immediate" / "Off" maps to the plan §15 column: Immediate -> live send, DailyDigest -> scheduled digest.
            new(NotificationEventKey.LearnerClassEnrollmentConfirmed, ApplicationUserRoles.Learner, "live_classes", "Class Enrollment Confirmed", "Confirm a learner has been enrolled in a live class and attach the calendar invite.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerClassCancelledByTutor, ApplicationUserRoles.Learner, "live_classes", "Class Cancelled by Tutor", "Notify learners when a tutor or admin cancels a live class.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerClassCancelledByUser, ApplicationUserRoles.Learner, "live_classes", "Class Cancellation Confirmed", "Confirm a self-initiated live class cancellation to the learner.", NotificationSeverity.Info, new(false, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerClassWaitlistOpening, ApplicationUserRoles.Learner, "live_classes", "Waitlist Slot Available", "Tell a waitlisted learner that a seat has opened up; they have one hour to claim it.", NotificationSeverity.Info, new(true, false, true, NotificationEmailMode.Off)),
            new(NotificationEventKey.LearnerClassFeedbackRequest, ApplicationUserRoles.Learner, "live_classes", "Class Feedback Request", "Ask learners to rate the live class twenty-four hours after it ends.", NotificationSeverity.Info, new(false, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.TutorClassStarting15Min, ApplicationUserRoles.Expert, "live_classes", "Class Starting In 15 Minutes", "Push a final-fifteen reminder to the tutor before their live class begins.", NotificationSeverity.Info, new(true, false, true, NotificationEmailMode.Off)),
            new(NotificationEventKey.TutorRecordingReady, ApplicationUserRoles.Expert, "live_classes", "Tutor Recording Ready", "Notify the tutor when their live class recording has finished processing.", NotificationSeverity.Info, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.TutorFeedbackReceivedDigest, ApplicationUserRoles.Expert, "live_classes", "Tutor Feedback Digest", "Daily 0600 UTC roll-up of learner feedback received on tutor's classes.", NotificationSeverity.Info, new(true, true, false, NotificationEmailMode.DailyDigest)),

            // Candidate access confirmation (brief of 20 Oct 2026). Both are transactional and policy-protected: a learner
            // preference, quiet hours, a frequency cap or a digest setting can never hold back "your access is ready".
            new(NotificationEventKey.LearnerAccessGranted, ApplicationUserRoles.Learner, "billing", "Access Activated", "Tell a learner, in the bell and feed, that a course, package, Recalls product or assessment entitlement is now usable.", NotificationSeverity.Success, new(true, false, true, NotificationEmailMode.Off)),
            new(NotificationEventKey.LearnerPlacementResultReady, ApplicationUserRoles.Learner, "results", "Placement Result Ready", "Tell a candidate, in the bell, by email and by push, that their placement test result is ready after it was assessed while they were away.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingResultUpdated, ApplicationUserRoles.Learner, "results", "Writing Result Updated", "Tell a candidate that a finished letter was read again, corrected or re-reviewed and assessed again, so its result changed.", NotificationSeverity.Info, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerReadingResultReleased, ApplicationUserRoles.Learner, "results", "Reading Result Ready", "Tell a candidate that a Reading attempt held because its paper was republished mid-attempt has now been marked and its result is ready.", NotificationSeverity.Success, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerWritingPaperCheckTranscript, ApplicationUserRoles.Learner, "results", "Check Handwritten Transcript (retired)", "Retired on 13 Nov 2026: a candidate is never asked to check or edit a transcript. Nothing sends this any more; the key stays so stored notices keep their meaning.", NotificationSeverity.Warning, new(true, true, true, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminWritingPaperHeldAlert, ApplicationUserRoles.Admin, "operations", "Held Paper Letter Alert", "Alert admins when a handwritten letter's result has been held for an hour by an unfinished release check, or a candidate's corrections could not be confirmed.", NotificationSeverity.Critical, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.AdminWritingPaperWordReview, ApplicationUserRoles.Admin, "operations", "Paper Writing Word Review", "Tell the owner, once per letter, that one or a few handwriting words could not be settled by the reads, the blind re-read or the verified handwriting memory and wait for a decision on the Admin Home. The message carries a count and a sign-in link, never the candidate, the letter or an image.", NotificationSeverity.Warning, new(true, true, false, NotificationEmailMode.Immediate)),
            new(NotificationEventKey.LearnerAccessGrantedEmail,ApplicationUserRoles.Learner, "billing", "Access Activated Email", "The one transactional email that lists everything activated together. Immediate, never a digest, never marketing.", NotificationSeverity.Success, new(false, true, false, NotificationEmailMode.Immediate))
        ];
    }

    private static string? BuildFallbackActionUrl(NotificationEventKey key)
    {
        if (!Entries.TryGetValue(key, out var entry))
        {
            return null;
        }

        return (entry.AudienceRole, entry.Category) switch
        {
            (ApplicationUserRoles.Learner, "account") => "/settings",
            (ApplicationUserRoles.Learner, "security") => "/settings/security",
            (ApplicationUserRoles.Learner, "billing") => "/billing",
            (ApplicationUserRoles.Learner, "lessons") => "/lessons",
            (ApplicationUserRoles.Learner, "learning") => "/learning-paths",
            (ApplicationUserRoles.Learner, "engagement") => "/dashboard",
            (ApplicationUserRoles.Learner, "marketing") => "/dashboard",
            (ApplicationUserRoles.Learner, "mocks") => "/mocks",
            (ApplicationUserRoles.Learner, "results") => "/history",
            (ApplicationUserRoles.Learner, "reminders") => "/goals",
            (ApplicationUserRoles.Learner, "speaking") => "/conversation",
            (ApplicationUserRoles.Learner, "writing") => "/lessons/writing",
            (ApplicationUserRoles.Expert, "speaking") => "/expert/private-speaking",
            (ApplicationUserRoles.Expert, "writing") => "/expert",
            (ApplicationUserRoles.Admin, "security") => "/admin/security",
            (ApplicationUserRoles.Admin, "operations") => "/admin",
            _ => entry.AudienceRole switch
            {
                ApplicationUserRoles.Expert => "/expert",
                ApplicationUserRoles.Admin => "/admin",
                _ => "/dashboard"
            }
        };
    }

    private static string ReadToken(IReadOnlyDictionary<string, string?> tokens, string key, string fallback)
        => tokens.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;

    /// <summary>
    /// Resolve the friendly "time until session" phrase for reminder notifications.
    /// Prefers the new <c>timeUntil</c> token (e.g. "24 hours", "15 minutes"); falls
    /// back to the legacy <c>hoursUntil</c> token (rendered as "{n} hours") for any
    /// reminders still emitted with hour-granularity payloads.
    /// </summary>
    private static string ReadReminderTimeUntil(IReadOnlyDictionary<string, string?> tokens)
    {
        if (tokens.TryGetValue("timeUntil", out var timeUntil) && !string.IsNullOrWhiteSpace(timeUntil))
        {
            return timeUntil;
        }

        if (tokens.TryGetValue("hoursUntil", out var hoursUntil) && !string.IsNullOrWhiteSpace(hoursUntil))
        {
            return $"{hoursUntil} hours";
        }

        return "a few hours";
    }

    /// <summary>"1 hour", "45 minutes", "1 hour 30 minutes" from the <c>minutesUntilStart</c> token the reminder worker sends.</summary>
    private static string ReadMinutesUntil(IReadOnlyDictionary<string, string?> tokens)
    {
        if (tokens.TryGetValue("minutesUntilStart", out var raw)
            && int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var minutes)
            && minutes > 0)
        {
            static string Minutes(int value) => value == 1 ? "1 minute" : $"{value} minutes";
            if (minutes < 60)
            {
                return Minutes(minutes);
            }

            var hours = minutes / 60;
            var rest = minutes % 60;
            var hourText = hours == 1 ? "1 hour" : $"{hours} hours";
            return rest == 0 ? hourText : $"{hourText} {Minutes(rest)}";
        }

        return ReadReminderTimeUntil(tokens);
    }

    private static string NormalizeSeverity(NotificationSeverity severity)
        => severity switch
        {
            NotificationSeverity.Info => "info",
            NotificationSeverity.Success => "success",
            NotificationSeverity.Warning => "warning",
            NotificationSeverity.Critical => "critical",
            _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unsupported notification severity.")
        };

    private static string NormalizeEmailMode(NotificationEmailMode emailMode)
        => emailMode switch
        {
            NotificationEmailMode.Off => "off",
            NotificationEmailMode.Immediate => "immediate",
            NotificationEmailMode.DailyDigest => "daily_digest",
            _ => throw new ArgumentOutOfRangeException(nameof(emailMode), emailMode, "Unsupported notification email mode.")
        };
}

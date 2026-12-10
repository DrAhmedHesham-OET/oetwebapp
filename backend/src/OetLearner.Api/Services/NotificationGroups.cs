using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

/// <summary>
/// The five candidate-facing notification groups (owner handover 2 Nov 2026, section 03). Event-level routing stays
/// exactly as it was: every learner event keeps its own channel defaults and its own stored override. A group is only
/// the plain-English way the candidate UI lets a person change many events at once, and the way the UI explains them.
/// </summary>
public enum NotificationGroup
{
    /// <summary>Purchases, receipts, security, access changes, freeze and resume confirmations. Locked, always delivered.</summary>
    Essential,

    /// <summary>Writing, Speaking, Reading, Listening, mock and tutor results and feedback.</summary>
    Results,

    /// <summary>Class, private speaking, mock and deadline reminders and confirmations.</summary>
    Classes,

    /// <summary>Study plan, streak and progress nudges. On by default, switch off any time.</summary>
    Motivation,

    /// <summary>Course launches and promotions. Off by default, explicit opt-in.</summary>
    Offers
}

public sealed record NotificationGroupInfo(
    NotificationGroup Group,
    string Key,
    string Label,
    string Description,
    string Example,
    bool Locked,
    string? LockedNote,
    bool DefaultEnabled);

public static class NotificationGroups
{
    /// <summary>
    /// The one mapping table. A learner event that is missing here falls back to <see cref="FallbackGroup"/> (account,
    /// billing, security and freeze categories are Essential; anything else has no group and stays a per-event setting
    /// only). Add every new learner event key here in the same commit that adds it to the catalogue.
    /// </summary>
    private static readonly IReadOnlyDictionary<NotificationEventKey, NotificationGroup> Map =
        new Dictionary<NotificationEventKey, NotificationGroup>
        {
        // Essential
        [NotificationEventKey.LearnerAccountCreated] = NotificationGroup.Essential, [NotificationEventKey.LearnerEmailVerificationRequested] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerPasswordResetRequested] = NotificationGroup.Essential, [NotificationEventKey.LearnerAccountStatusChanged] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerInvoiceGenerated] = NotificationGroup.Essential, [NotificationEventKey.LearnerInvoiceFailed] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerPaymentSucceeded] = NotificationGroup.Essential, [NotificationEventKey.LearnerPaymentFailed] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerRefundProcessed] = NotificationGroup.Essential, [NotificationEventKey.LearnerSubscriptionChanged] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerSubscriptionCancelled] = NotificationGroup.Essential, [NotificationEventKey.LearnerRenewalComing] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerTrialStarted] = NotificationGroup.Essential, [NotificationEventKey.LearnerTrialEnding] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerTrialExpired] = NotificationGroup.Essential, [NotificationEventKey.LearnerCouponApplied] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerCreditsLow] = NotificationGroup.Essential, [NotificationEventKey.LearnerCreditsExpiring] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerAccessGranted] = NotificationGroup.Essential, [NotificationEventKey.LearnerAccessGrantedEmail] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerFreezeRequested] = NotificationGroup.Essential, [NotificationEventKey.LearnerFreezeApproved] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerFreezeRejected] = NotificationGroup.Essential, [NotificationEventKey.LearnerFreezeStarted] = NotificationGroup.Essential,
        [NotificationEventKey.LearnerFreezeEnded] = NotificationGroup.Essential,
        // Results
        [NotificationEventKey.LearnerEvaluationCompleted] = NotificationGroup.Results, [NotificationEventKey.LearnerEvaluationFailed] = NotificationGroup.Results,
        [NotificationEventKey.LearnerMockReportReady] = NotificationGroup.Results, [NotificationEventKey.LearnerMockAutoScoreReady] = NotificationGroup.Results,
        [NotificationEventKey.LearnerMockTeacherFeedbackReady] = NotificationGroup.Results, [NotificationEventKey.LearnerMockSubmitted] = NotificationGroup.Results,
        [NotificationEventKey.LearnerReviewRequested] = NotificationGroup.Results, [NotificationEventKey.LearnerReviewCompleted] = NotificationGroup.Results,
        [NotificationEventKey.LearnerReviewReworkRequested] = NotificationGroup.Results, [NotificationEventKey.LearnerSpeakingRecordingReady] = NotificationGroup.Results,
        [NotificationEventKey.LearnerSpeakingFeedbackReady] = NotificationGroup.Results, [NotificationEventKey.LearnerPrivateSpeakingRecordingReceived] = NotificationGroup.Results,
        [NotificationEventKey.LearnerWritingSubmitted] = NotificationGroup.Results, [NotificationEventKey.LearnerWritingTeacherAssigned] = NotificationGroup.Results,
        [NotificationEventKey.LearnerWritingFeedbackReady] = NotificationGroup.Results, [NotificationEventKey.LearnerWritingRewriteRequested] = NotificationGroup.Results,
        [NotificationEventKey.LearnerWritingRewriteOverdue] = NotificationGroup.Results, [NotificationEventKey.LearnerReadinessUpdated] = NotificationGroup.Results,
        [NotificationEventKey.LearnerPlacementResultReady] = NotificationGroup.Results,
        [NotificationEventKey.LearnerWritingResultUpdated] = NotificationGroup.Results,
        [NotificationEventKey.LearnerReadingResultReleased] = NotificationGroup.Results,
        [NotificationEventKey.LearnerWritingPaperCheckTranscript] = NotificationGroup.Results,
        // Classes
        [NotificationEventKey.LearnerPrivateSpeakingBooked] = NotificationGroup.Classes, [NotificationEventKey.LearnerPrivateSpeakingReminder] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerPrivateSpeakingCancelled] = NotificationGroup.Classes, [NotificationEventKey.LearnerPrivateSpeakingRescheduled] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerPrivateSpeakingNoShow] = NotificationGroup.Classes, [NotificationEventKey.LearnerClassBookingConfirmed] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerLiveClassCancelled] = NotificationGroup.Classes, [NotificationEventKey.LearnerLiveClassReminder] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerLiveClassRecordingReady] = NotificationGroup.Classes, [NotificationEventKey.LearnerClassEnrollmentConfirmed] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerClassCancelledByTutor] = NotificationGroup.Classes, [NotificationEventKey.LearnerClassCancelledByUser] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerClassWaitlistOpening] = NotificationGroup.Classes, [NotificationEventKey.LearnerClassFeedbackRequest] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerMissedLesson] = NotificationGroup.Classes, [NotificationEventKey.LearnerMockScheduled] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerMockReminder24h] = NotificationGroup.Classes, [NotificationEventKey.LearnerMockReminder2h] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerMockReminder1h] = NotificationGroup.Classes, [NotificationEventKey.LearnerMockReminder30m] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerMockReminder15m] = NotificationGroup.Classes, [NotificationEventKey.LearnerMockTechnicalCheck] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerMockStarted] = NotificationGroup.Classes, [NotificationEventKey.LearnerMockIncomplete] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerSpeakingBooked] = NotificationGroup.Classes, [NotificationEventKey.LearnerSpeakingReminder24h] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerSpeakingReminder30m] = NotificationGroup.Classes, [NotificationEventKey.LearnerSpeakingTutorJoined] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerSpeakingStudentLate] = NotificationGroup.Classes, [NotificationEventKey.LearnerSpeakingRescheduleNeeded] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerWritingAssigned] = NotificationGroup.Classes, [NotificationEventKey.LearnerWritingDeadlineReminder] = NotificationGroup.Classes,
        [NotificationEventKey.LearnerHomeworkDue] = NotificationGroup.Classes, [NotificationEventKey.LearnerLessonUnlocked] = NotificationGroup.Classes,
        // Motivation
        [NotificationEventKey.LearnerStudyPlanRegenerated] = NotificationGroup.Motivation, [NotificationEventKey.LearnerStudyPlanDueReminder] = NotificationGroup.Motivation,
        [NotificationEventKey.LearnerCompanionReminder] = NotificationGroup.Motivation, [NotificationEventKey.LearnerCompanionWeeklyProgress] = NotificationGroup.Motivation,
        [NotificationEventKey.LearnerCompanionPositiveMoment] = NotificationGroup.Motivation, [NotificationEventKey.LearnerDailyStudyReminder] = NotificationGroup.Motivation,
        [NotificationEventKey.LearnerWeakSkillReminder] = NotificationGroup.Motivation, [NotificationEventKey.LearnerStreakReminder] = NotificationGroup.Motivation,
        [NotificationEventKey.LearnerMockRetakeRecommended] = NotificationGroup.Motivation, [NotificationEventKey.LearnerInactiveNudge] = NotificationGroup.Motivation,
        [NotificationEventKey.LearnerExamUrgencyReminder] = NotificationGroup.Motivation,
        // Offers
        [NotificationEventKey.LearnerTrialConversionNudge] = NotificationGroup.Offers, [NotificationEventKey.LearnerAbandonedCheckout] = NotificationGroup.Offers,
        [NotificationEventKey.LearnerWinBack] = NotificationGroup.Offers, [NotificationEventKey.LearnerCourseLaunch] = NotificationGroup.Offers,
        };

    public static IReadOnlyList<NotificationGroupInfo> All { get; } =
    [
        new(NotificationGroup.Essential, "essential", "Essential account & security",
            "Purchases and receipts, sign-in and security, access changes, and freeze and resume confirmations.",
            "Your subscription has resumed",
            true, "Always delivered when needed. These cannot be switched off.", true),
        new(NotificationGroup.Results, "results", "Assessment results & feedback",
            "When your Writing, Speaking, Reading or Listening results, mock reports and tutor feedback are ready.",
            "Your writing feedback is ready",
            false, null, true),
        new(NotificationGroup.Classes, "classes", "Classes & exam reminders",
            "Booking confirmations and reminders for classes, private speaking sessions, mock exams and deadlines.",
            "Class starts tomorrow",
            false, "Booking confirmations and your one-hour session reminder are always sent.", true),
        new(NotificationGroup.Motivation, "motivation", "Study motivation & streaks",
            "Gentle nudges to keep studying: daily plan reminders, streaks and your weekly progress.",
            "You are 2 days from a 7-day streak",
            false, null, true),
        new(NotificationGroup.Offers, "offers", "Offers & promotions",
            "News about new courses, discounts and special offers. Only sent if you switch it on.",
            "A new course has just launched",
            false, null, false)
    ];

    public static NotificationGroupInfo Info(NotificationGroup group) => All[(int)group];

    public static string KeyOf(NotificationGroup group) => Info(group).Key;

    public static bool TryParseKey(string? value, out NotificationGroup group)
    {
        foreach (var info in All)
        {
            if (string.Equals(info.Key, value?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                group = info.Group;
                return true;
            }
        }

        group = default;
        return false;
    }

    public static NotificationGroup? GroupOf(NotificationEventKey key)
    {
        if (Map.TryGetValue(key, out var group))
        {
            return group;
        }

        return FallbackGroup(key);
    }

    private static NotificationGroup? FallbackGroup(NotificationEventKey key)
    {
        var name = Enum.GetName(key) ?? string.Empty;
        if (!name.StartsWith("Learner", StringComparison.Ordinal))
        {
            return null;
        }

        // A learner event nobody mapped yet: only the unambiguous service categories are grouped. The category comes from
        // the catalogue itself, so a new billing / account / security / freeze event is Essential without a code change.
        var category = NotificationCatalog.TryGetCategory(key);
        return category is "billing" or "account" or "security" or "freeze" ? NotificationGroup.Essential : null;
    }

    /// <summary>The learner event keys of a group, in catalogue order.</summary>
    public static IReadOnlyList<NotificationEventKey> Members(NotificationGroup group)
        => NotificationCatalog.All
            .Where(entry => entry.AudienceRole == ApplicationUserRoles.Learner && GroupOf(entry.Key) == group)
            .Select(entry => entry.Key)
            .ToArray();

    /// <summary>
    /// Essential events are delivered in the notification centre and by email whatever the candidate has chosen before
    /// (a legacy opt-out of a receipt, a freeze confirmation or a credit warning no longer silences it). Admin policy and
    /// the system switches still apply, and push stays the candidate's own choice.
    /// </summary>
    public static bool IsEssential(NotificationEventKey key) => GroupOf(key) == NotificationGroup.Essential;

    /// <summary>
    /// Events the candidate asked for or consented to somewhere else (a reminder Sami set at their request, the consented
    /// weekly summary and positive-moment prompts). They keep their own built-in default, a group switch still changes
    /// them, but they are left out when the group's on / off state is worked out so they cannot make a group look on.
    /// </summary>
    public static bool IsGroupStateNeutral(NotificationEventKey key)
        => key is NotificationEventKey.LearnerCompanionReminder
            or NotificationEventKey.LearnerCompanionWeeklyProgress
            or NotificationEventKey.LearnerCompanionPositiveMoment;

    /// <summary>
    /// Quiet hours defer only non-urgent push. Urgent: policy-protected events, critical severity, every Essential event
    /// and every class / exam reminder (a reminder pushed after the session starts would be worthless).
    /// </summary>
    public static bool IsQuietHoursUrgent(NotificationCatalogEntry entry)
        => NotificationCatalog.IsPolicyProtected(entry)
           || entry.DefaultSeverity == NotificationSeverity.Critical
           || GroupOf(entry.Key) is NotificationGroup.Essential or NotificationGroup.Classes;
}

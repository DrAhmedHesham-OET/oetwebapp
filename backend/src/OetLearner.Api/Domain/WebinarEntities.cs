using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

// Webinars Management System (owner brief 21 Nov 2026; docs/WEBINARS.md). The website is the registration and management
// system of record; Zoom is only the live delivery platform. Times are stored in UTC with the event's IANA time zone.

/// <summary>Publication state chosen by the admin. "Upcoming", "Live" and "Completed" are derived from the clock, never stored.</summary>
public static class WebinarStatuses
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Cancelled = "cancelled";
    public const string Archived = "archived";

    public static readonly IReadOnlyList<string> All = [Draft, Published, Cancelled, Archived];
}

public static class WebinarVisibilities
{
    /// <summary>Listed on the public directory.</summary>
    public const string Public = "public";

    /// <summary>Reachable only by its link; never listed.</summary>
    public const string Unlisted = "unlisted";

    public static readonly IReadOnlyList<string> All = [Public, Unlisted];
}

/// <summary>How an optional registration field behaves on the form.</summary>
public static class WebinarFieldModes
{
    public const string Hidden = "hidden";
    public const string Optional = "optional";
    public const string Required = "required";

    public static readonly IReadOnlyList<string> All = [Hidden, Optional, Required];
}

public static class WebinarZoomModes
{
    /// <summary>No Zoom session yet: the event cannot be published.</summary>
    public const string None = "none";

    /// <summary>Linked through the Zoom API: every registrant gets a personal, Zoom-issued join link; attendance is matched per registrant.</summary>
    public const string Api = "api";

    /// <summary>A shared link typed by the admin (operational fallback). Attendance tracking is limited.</summary>
    public const string Manual = "manual";

    public static readonly IReadOnlyList<string> All = [None, Api, Manual];
}

public static class WebinarZoomEventTypes
{
    public const string Meeting = "meeting";
    public const string Webinar = "webinar";

    public static readonly IReadOnlyList<string> All = [Meeting, Webinar];
}

public static class WebinarRegistrationStatuses
{
    /// <summary>Stored; the Zoom registrant is still being created (or will be retried).</summary>
    public const string Provisioning = "provisioning";

    /// <summary>Provisioned (Zoom registrant approved, or manual-link mode): the invitation can be sent.</summary>
    public const string Confirmed = "confirmed";

    /// <summary>Zoom holds the registrant for manual approval: no link is sent until Zoom approves it.</summary>
    public const string PendingApproval = "pending_approval";

    /// <summary>Zoom refused the registrant permanently (for example denied). Shown in Admin with the reason.</summary>
    public const string Failed = "failed";

    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All = [Provisioning, Confirmed, PendingApproval, Failed, Cancelled];

    public static bool IsActive(string status) => status != Cancelled;
}

/// <summary>Exact attendance rules (brief section 4.3).</summary>
public static class WebinarAttendanceStatuses
{
    /// <summary>Registration stored; no attendance decision yet (before or during the event, or before any report sync).</summary>
    public const string Registered = "registered";

    /// <summary>Matched to reliable Zoom participant / registrant evidence.</summary>
    public const string Attended = "attended";

    /// <summary>A complete Zoom report confirms no attendance match after the event.</summary>
    public const string NotAttended = "not_attended";

    /// <summary>The report is unavailable or incomplete, or the participant identity cannot be matched confidently.</summary>
    public const string Unverified = "unverified";

    public static readonly IReadOnlyList<string> All = [Registered, Attended, NotAttended, Unverified];
}

public static class WebinarAttendanceSources
{
    public const string ZoomReport = "zoom_report";
    public const string Manual = "manual_correction";
}

public static class WebinarAttendanceSyncStatuses
{
    public const string NotSynced = "not_synced";
    public const string Complete = "complete";

    /// <summary>A report was read but it could not settle everyone (unmatched participants, or manual-link mode).</summary>
    public const string Partial = "partial";

    /// <summary>Zoom has no report for this event (not available yet, plan without reports, or nothing linked).</summary>
    public const string Unavailable = "unavailable";

    public const string Failed = "failed";
}

public static class WebinarMessageKinds
{
    public const string Confirmation = "confirmation";
    public const string Pending = "pending";
    public const string Resend = "resend";
    public const string Rescheduled = "rescheduled";
    public const string Updated = "updated";
    public const string Cancelled = "cancelled";
    public const string Reminder = "reminder";
    public const string FollowUp = "follow_up";
    public const string Test = "test";

    public static readonly IReadOnlyList<string> All = [Confirmation, Pending, Resend, Rescheduled, Updated, Cancelled, Reminder, FollowUp, Test];
}

public static class WebinarMessageStatuses
{
    public const string Queued = "queued";
    public const string Sending = "sending";
    public const string Sent = "sent";
    public const string Failed = "failed";

    /// <summary>The send was interrupted after the provider may have taken it: never re-sent automatically (no duplicate invitations).</summary>
    public const string Unconfirmed = "unconfirmed";

    /// <summary>Not sent because it no longer applies (registration cancelled, event cancelled before a reminder, ...).</summary>
    public const string Skipped = "skipped";
}

/// <summary>One webinar event. Every field is owner-editable from Admin &gt; Webinars.</summary>
[Index(nameof(Slug), IsUnique = true)]
[Index(nameof(Status), nameof(StartsAt))]
public class Webinar
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(120)]
    public string Slug { get; set; } = default!;

    [MaxLength(200)]
    public string Title { get; set; } = default!;

    [MaxLength(300)]
    public string? Subtitle { get; set; }

    /// <summary>Owner text in the small safe markup (<c>EmailCampaignMarkup</c> rules).</summary>
    public string DescriptionMarkup { get; set; } = string.Empty;

    public string AgendaMarkup { get; set; } = string.Empty;

    [MaxLength(200)]
    public string PresenterName { get; set; } = default!;

    [MaxLength(200)]
    public string? PresenterTitle { get; set; }

    [MaxLength(1000)]
    public string? PresenterBio { get; set; }

    /// <summary>File name under the public webinar image folder; null = none.</summary>
    [MaxLength(300)]
    public string? SpeakerPhotoKey { get; set; }

    [MaxLength(300)]
    public string? PosterKey { get; set; }

    [MaxLength(300)]
    public string? PosterAltText { get; set; }

    /// <summary>Who the webinar is for, in the owner's words.</summary>
    [MaxLength(500)]
    public string? Audience { get; set; }

    /// <summary>Comma-separated professions it targets (empty = all).</summary>
    [MaxLength(500)]
    public string? ProfessionsCsv { get; set; }

    [MaxLength(64)]
    public string Language { get; set; } = "English";

    /// <summary>Canonical start instant (UTC).</summary>
    public DateTimeOffset StartsAt { get; set; }

    public int DurationMinutes { get; set; }

    /// <summary>The event's IANA time zone (for example Europe/London, Africa/Cairo).</summary>
    [MaxLength(64)]
    public string TimeZoneId { get; set; } = "Europe/London";

    public DateTimeOffset? RegistrationOpensAt { get; set; }

    public DateTimeOffset? RegistrationClosesAt { get; set; }

    /// <summary><see cref="WebinarStatuses"/>.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = WebinarStatuses.Draft;

    /// <summary><see cref="WebinarVisibilities"/>.</summary>
    [MaxLength(16)]
    public string Visibility { get; set; } = WebinarVisibilities.Public;

    public bool IsFeatured { get; set; }

    /// <summary>Null = no limit.</summary>
    public int? Capacity { get; set; }

    public bool RegistrationDisabled { get; set; }

    /// <summary><see cref="WebinarFieldModes"/>.</summary>
    [MaxLength(16)]
    public string PhoneField { get; set; } = WebinarFieldModes.Optional;

    [MaxLength(16)]
    public string ProfessionField { get; set; } = WebinarFieldModes.Optional;

    [MaxLength(16)]
    public string CountryField { get; set; } = WebinarFieldModes.Optional;

    /// <summary><see cref="WebinarZoomModes"/>.</summary>
    [MaxLength(16)]
    public string ZoomMode { get; set; } = WebinarZoomModes.None;

    /// <summary><see cref="WebinarZoomEventTypes"/>.</summary>
    [MaxLength(16)]
    public string ZoomEventType { get; set; } = WebinarZoomEventTypes.Meeting;

    /// <summary>The Zoom meeting / webinar number.</summary>
    [MaxLength(32)]
    public string? ZoomEventId { get; set; }

    /// <summary>For a recurring Zoom event: the occurrence this webinar is.</summary>
    [MaxLength(32)]
    public string? ZoomOccurrenceId { get; set; }

    /// <summary>The Zoom user (id or email) that hosts it. Null = the platform default host.</summary>
    [MaxLength(128)]
    public string? ZoomHostUserId { get; set; }

    /// <summary>Zoom approval type read from the event (0 automatic, 1 manual, 2 no registration).</summary>
    public int? ZoomApprovalType { get; set; }

    /// <summary>Manual mode: the shared join link. API mode: the event's generic link (admin reference only). Never public.</summary>
    [MaxLength(1000)]
    public string? ZoomJoinUrl { get; set; }

    [MaxLength(16)]
    public string ZoomSyncStatus { get; set; } = "not_linked";

    [MaxLength(500)]
    public string? ZoomSyncError { get; set; }

    public DateTimeOffset? ZoomSyncedAt { get; set; }

    [MaxLength(300)]
    public string ConfirmationSubject { get; set; } = default!;

    [MaxLength(300)]
    public string? ConfirmationPreheader { get; set; }

    public string ConfirmationBodyMarkup { get; set; } = string.Empty;

    [MaxLength(80)]
    public string ConfirmationCtaLabel { get; set; } = "Join on Zoom";

    /// <summary>Optional sender display name (the verified sending address never changes).</summary>
    [MaxLength(128)]
    public string? SenderDisplayName { get; set; }

    /// <summary>Rises with every change to the confirmation email wording.</summary>
    public int EmailVersion { get; set; } = 1;

    public int LastTestEmailVersion { get; set; }

    public DateTimeOffset? LastTestEmailAt { get; set; }

    [MaxLength(256)]
    public string? LastTestEmailTo { get; set; }

    public bool RemindersEnabled { get; set; } = true;

    /// <summary>Hours before the start, comma separated (for example "24,1").</summary>
    [MaxLength(64)]
    public string ReminderHoursCsv { get; set; } = "24,1";

    public bool FollowUpEnabled { get; set; }

    [MaxLength(300)]
    public string? FollowUpSubject { get; set; }

    public string FollowUpBodyMarkup { get; set; } = string.Empty;

    public int FollowUpHoursAfter { get; set; } = 2;

    [MaxLength(1000)]
    public string? RecordingUrl { get; set; }

    public string ResourcesMarkup { get; set; } = string.Empty;

    /// <summary>Only when true are the recording and resources shown publicly.</summary>
    public bool ReplayPublished { get; set; }

    /// <summary>Admin-only notes.</summary>
    public string? PostEventNotes { get; set; }

    [MaxLength(16)]
    public string AttendanceSyncStatus { get; set; } = WebinarAttendanceSyncStatuses.NotSynced;

    public DateTimeOffset? AttendanceSyncedAt { get; set; }

    [MaxLength(500)]
    public string? AttendanceSyncError { get; set; }

    /// <summary>When the worker should next read the Zoom report; null = no automatic sync due.</summary>
    public DateTimeOffset? AttendanceSyncDueAt { get; set; }

    public int AttendanceSyncAttempts { get; set; }

    /// <summary>Participants in the last report that matched no registration.</summary>
    public int UnmatchedParticipants { get; set; }

    /// <summary>Rises with every reschedule; message de-duplication keys include it so a new time gets new reminders.</summary>
    public int ScheduleVersion { get; set; } = 1;

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    [MaxLength(500)]
    public string? CancellationReason { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }

    public DateTimeOffset? RescheduledAt { get; set; }

    [MaxLength(64)]
    public string? DuplicatedFromId { get; set; }

    [MaxLength(64)]
    public string CreatedByAdminId { get; set; } = default!;

    [MaxLength(128)]
    public string CreatedByAdminName { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One person's registration for one webinar. One per email per webinar (case-insensitive).</summary>
[Index(nameof(WebinarId), nameof(EmailNormalized), IsUnique = true)]
[Index(nameof(JoinToken), IsUnique = true)]
[Index(nameof(EmailNormalized))]
[Index(nameof(UserId))]
[Index(nameof(Status), nameof(ZoomNextAttemptAt))]
public class WebinarRegistration
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string WebinarId { get; set; } = default!;

    /// <summary>Linked account, set only from a verified identity (signed in with a verified email).</summary>
    [MaxLength(64)]
    public string? UserId { get; set; }

    [MaxLength(100)]
    public string FirstName { get; set; } = default!;

    [MaxLength(100)]
    public string LastName { get; set; } = default!;

    [MaxLength(256)]
    public string Email { get; set; } = default!;

    [MaxLength(256)]
    public string EmailNormalized { get; set; } = default!;

    [MaxLength(40)]
    public string? Phone { get; set; }

    [MaxLength(64)]
    public string? Profession { get; set; }

    [MaxLength(80)]
    public string? Country { get; set; }

    /// <summary>Separate, optional, unticked opt-in. Never required to attend.</summary>
    public bool MarketingConsent { get; set; }

    public DateTimeOffset? MarketingConsentAt { get; set; }

    [MaxLength(32)]
    public string PrivacyPolicyVersion { get; set; } = default!;

    /// <summary>Campaign attribution (website, whatsapp, a utm_source ...).</summary>
    [MaxLength(120)]
    public string? Source { get; set; }

    [MaxLength(200)]
    public string? SourceCampaign { get; set; }

    /// <summary>Salted hash of the registering IP address (abuse review only).</summary>
    [MaxLength(64)]
    public string? IpHash { get; set; }

    /// <summary><see cref="WebinarRegistrationStatuses"/>.</summary>
    [MaxLength(24)]
    public string Status { get; set; } = WebinarRegistrationStatuses.Provisioning;

    /// <summary>Secret for the personal fallback join address. Never shown to anyone but this registrant.</summary>
    [MaxLength(64)]
    public string JoinToken { get; set; } = default!;

    [MaxLength(128)]
    public string? ZoomRegistrantId { get; set; }

    /// <summary>The Zoom-issued personal join link (API mode). Never public.</summary>
    [MaxLength(1000)]
    public string? ZoomJoinUrl { get; set; }

    /// <summary>The Zoom event the registrant was created in; a replaced event re-provisions everyone.</summary>
    [MaxLength(32)]
    public string? ZoomEventIdProvisioned { get; set; }

    [MaxLength(24)]
    public string? ZoomStatus { get; set; }

    [MaxLength(500)]
    public string? ZoomError { get; set; }

    public int ZoomAttempts { get; set; }

    public DateTimeOffset? ZoomNextAttemptAt { get; set; }

    /// <summary>pending | sent | failed | not_applicable: the latest confirmation-type message for this registration.</summary>
    [MaxLength(16)]
    public string EmailStatus { get; set; } = "pending";

    public DateTimeOffset? ConfirmationSentAt { get; set; }

    public DateTimeOffset? LastEmailAttemptAt { get; set; }

    [MaxLength(300)]
    public string? LastEmailError { get; set; }

    public int ResendCount { get; set; }

    public DateTimeOffset? ResendWindowStartedAt { get; set; }

    public DateTimeOffset? LastResendAt { get; set; }

    /// <summary><see cref="WebinarAttendanceStatuses"/>.</summary>
    [MaxLength(16)]
    public string AttendanceStatus { get; set; } = WebinarAttendanceStatuses.Registered;

    /// <summary><see cref="WebinarAttendanceSources"/>.</summary>
    [MaxLength(24)]
    public string? AttendanceSource { get; set; }

    public DateTimeOffset? FirstJoinAt { get; set; }

    public DateTimeOffset? LastLeaveAt { get; set; }

    /// <summary>Summed across every join (rejoins included), from Zoom report data.</summary>
    public int? TotalDurationSeconds { get; set; }

    public int JoinCount { get; set; }

    public DateTimeOffset? AttendanceSyncedAt { get; set; }

    [MaxLength(500)]
    public string? AttendanceOverrideReason { get; set; }

    [MaxLength(128)]
    public string? AttendanceOverrideBy { get; set; }

    public DateTimeOffset? AttendanceOverrideAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    [MaxLength(300)]
    public string? CancelledReason { get; set; }

    /// <summary>Personal data removed (retention or erasure). Counts stay.</summary>
    public DateTimeOffset? AnonymisedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// The webinar email outbox AND send log. A row is written in the same transaction as the change that needs it, so a
/// registration is never lost when the mail provider is down; the worker claims a row before sending it, so nothing is sent twice.
/// </summary>
[Index(nameof(DedupeKey), IsUnique = true)]
[Index(nameof(Status), nameof(NextAttemptAt))]
[Index(nameof(WebinarId), nameof(CreatedAt))]
[Index(nameof(RegistrationId))]
public class WebinarMessage
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string WebinarId { get; set; } = default!;

    [MaxLength(64)]
    public string? RegistrationId { get; set; }

    /// <summary><see cref="WebinarMessageKinds"/>.</summary>
    [MaxLength(24)]
    public string Kind { get; set; } = default!;

    [MaxLength(200)]
    public string DedupeKey { get; set; } = default!;

    [MaxLength(256)]
    public string ToEmail { get; set; } = default!;

    /// <summary>The subject actually sent (filled when sent).</summary>
    [MaxLength(300)]
    public string? Subject { get; set; }

    /// <summary>Extra content for this message only (the admin's note on a reschedule or cancellation, the previous time).</summary>
    public string PayloadJson { get; set; } = "{}";

    /// <summary><see cref="WebinarMessageStatuses"/>.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = WebinarMessageStatuses.Queued;

    public int Attempts { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public DateTimeOffset? ClaimedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    [MaxLength(500)]
    public string? LastError { get; set; }

    [MaxLength(256)]
    public string? ProviderMessageId { get; set; }

    [MaxLength(128)]
    public string RequestedBy { get; set; } = "system";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One join/leave segment from a Zoom participant report: the attendance evidence.</summary>
[Index(nameof(WebinarId), nameof(RegistrationId))]
public class WebinarAttendanceSegment
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string WebinarId { get; set; } = default!;

    /// <summary>Null = a participant that matched no registration.</summary>
    [MaxLength(64)]
    public string? RegistrationId { get; set; }

    /// <summary>The Zoom meeting instance (UUID) the report came from: maps evidence to the right occurrence.</summary>
    [MaxLength(128)]
    public string? ZoomInstanceUuid { get; set; }

    [MaxLength(128)]
    public string? ZoomRegistrantId { get; set; }

    [MaxLength(128)]
    public string? ZoomParticipantId { get; set; }

    [MaxLength(200)]
    public string? DisplayName { get; set; }

    [MaxLength(256)]
    public string? Email { get; set; }

    public DateTimeOffset? JoinAt { get; set; }

    public DateTimeOffset? LeaveAt { get; set; }

    public int DurationSeconds { get; set; }

    /// <summary>registrant_id | email | none.</summary>
    [MaxLength(24)]
    public string MatchedBy { get; set; } = "none";

    [MaxLength(24)]
    public string Source { get; set; } = WebinarAttendanceSources.ZoomReport;

    public DateTimeOffset SyncedAt { get; set; }
}

namespace OetLearner.Api.Services.Webinars;

public sealed record WebinarAdmin(string Id, string Name, string? Email);

/// <summary>The full editor form. The page always sends every field (full replace).</summary>
public sealed record WebinarInput(
    string? Title,
    string? Subtitle,
    string? Slug,
    string? DescriptionMarkup,
    string? AgendaMarkup,
    string? PresenterName,
    string? PresenterTitle,
    string? PresenterBio,
    string? PosterAltText,
    string? Audience,
    IReadOnlyList<string>? Professions,
    string? Language,
    DateTimeOffset? StartsAt,
    int? DurationMinutes,
    string? TimeZoneId,
    DateTimeOffset? RegistrationOpensAt,
    DateTimeOffset? RegistrationClosesAt,
    string? Visibility,
    bool IsFeatured,
    int? Capacity,
    bool RegistrationDisabled,
    string? PhoneField,
    string? ProfessionField,
    string? CountryField,
    string? ConfirmationSubject,
    string? ConfirmationPreheader,
    string? ConfirmationBodyMarkup,
    string? ConfirmationCtaLabel,
    string? SenderDisplayName,
    bool RemindersEnabled,
    string? ReminderHoursCsv,
    bool FollowUpEnabled,
    string? FollowUpSubject,
    string? FollowUpBodyMarkup,
    int? FollowUpHoursAfter,
    string? RecordingUrl,
    string? ResourcesMarkup,
    bool ReplayPublished,
    string? PostEventNotes);

public sealed record WebinarCreateRequest(string? Title);

public sealed record WebinarIssue(string Field, string Code, string Message, bool Blocking);

public sealed record WebinarCounts(
    int Registered,
    int Confirmed,
    int PendingApproval,
    int Provisioning,
    int ZoomFailed,
    int Cancelled,
    int Attended,
    int NotAttended,
    int Unverified,
    int AwaitingAttendance,
    int EmailSent,
    int EmailFailed,
    int EmailPending,
    long TotalDurationSeconds);

public sealed record WebinarAdminView(
    string Id,
    string Slug,
    string Title,
    string? Subtitle,
    string DescriptionMarkup,
    string AgendaMarkup,
    string PresenterName,
    string? PresenterTitle,
    string? PresenterBio,
    string? SpeakerPhotoUrl,
    string? PosterUrl,
    string? PosterAltText,
    string? Audience,
    IReadOnlyList<string> Professions,
    string Language,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int DurationMinutes,
    string TimeZoneId,
    string TimeZoneLabel,
    string LocalStartText,
    IReadOnlyList<string> Conversions,
    DateTimeOffset? RegistrationOpensAt,
    DateTimeOffset? RegistrationClosesAt,
    string Status,
    string Phase,
    string RegistrationState,
    string Visibility,
    bool IsFeatured,
    int? Capacity,
    bool RegistrationDisabled,
    string PhoneField,
    string ProfessionField,
    string CountryField,
    string ZoomMode,
    string ZoomEventType,
    string? ZoomEventId,
    string? ZoomOccurrenceId,
    string? ZoomHostUserId,
    int? ZoomApprovalType,
    string? ZoomJoinUrl,
    string ZoomSyncStatus,
    string? ZoomSyncError,
    DateTimeOffset? ZoomSyncedAt,
    string ConfirmationSubject,
    string? ConfirmationPreheader,
    string ConfirmationBodyMarkup,
    string ConfirmationCtaLabel,
    string? SenderDisplayName,
    int EmailVersion,
    bool TestEmailIsCurrent,
    DateTimeOffset? LastTestEmailAt,
    string? LastTestEmailTo,
    bool RemindersEnabled,
    string ReminderHoursCsv,
    bool FollowUpEnabled,
    string? FollowUpSubject,
    string FollowUpBodyMarkup,
    int FollowUpHoursAfter,
    string? RecordingUrl,
    string ResourcesMarkup,
    bool ReplayPublished,
    string? PostEventNotes,
    string AttendanceSyncStatus,
    DateTimeOffset? AttendanceSyncedAt,
    string? AttendanceSyncError,
    DateTimeOffset? AttendanceSyncDueAt,
    int UnmatchedParticipants,
    int ScheduleVersion,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset? RescheduledAt,
    string? DuplicatedFromId,
    string CreatedByAdminName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string PublicUrl,
    WebinarCounts Counts,
    IReadOnlyList<WebinarIssue> Issues);

public sealed record WebinarListItem(
    string Id,
    string Slug,
    string Title,
    string Status,
    string Phase,
    string RegistrationState,
    DateTimeOffset StartsAt,
    int DurationMinutes,
    string TimeZoneId,
    string LocalStartText,
    string Visibility,
    bool IsFeatured,
    int? Capacity,
    string ZoomMode,
    string AttendanceSyncStatus,
    WebinarCounts Counts);

public sealed record WebinarOverview(
    int TotalWebinars,
    int Drafts,
    int Upcoming,
    int Live,
    int Completed,
    int Cancelled,
    int Archived,
    int RegistrationsUpcoming,
    int AttendedCompleted,
    int RegisteredCompleted,
    int EmailFailures,
    int EmailUnconfirmed,
    int ZoomFailures,
    int AttendanceSyncProblems,
    IReadOnlyList<WebinarListItem> NextEvents,
    WebinarReadiness Readiness);

public sealed record WebinarReadiness(
    bool ZoomReady,
    bool ZoomSandbox,
    string? ZoomMessage,
    string? DefaultZoomHost,
    string SupportEmail,
    IReadOnlyList<string> Professions,
    string DefaultTimeZone,
    int DefaultDurationMinutes,
    IReadOnlyList<string> TemplateVariables);

public sealed record WebinarZoomRequest(
    string? Mode,
    string? EventType,
    string? EventId,
    string? OccurrenceId,
    string? HostUserId,
    string? JoinUrl,
    bool NotifyRegistrants,
    string? AdminMessage);

public sealed record WebinarRescheduleRequest(
    DateTimeOffset StartsAt,
    int DurationMinutes,
    string? TimeZoneId,
    bool NotifyRegistrants,
    string? AdminMessage);

public sealed record WebinarCancelRequest(string? Reason, bool NotifyRegistrants, string? AdminMessage);

public sealed record WebinarEmailPreviewRequest(string? Kind, WebinarInput? Input);

public sealed record WebinarEmailTestRequest(string? To, string? Kind);

public sealed record WebinarRegistrantView(
    string Id,
    string WebinarId,
    string WebinarTitle,
    string FirstName,
    string LastName,
    string Email,
    string? Phone,
    string? Profession,
    string? Country,
    bool MarketingConsent,
    DateTimeOffset? MarketingConsentAt,
    string PrivacyPolicyVersion,
    string? Source,
    string? SourceCampaign,
    bool LinkedAccount,
    string Status,
    string? ZoomRegistrantId,
    string? ZoomStatus,
    string? ZoomError,
    int ZoomAttempts,
    string EmailStatus,
    DateTimeOffset? ConfirmationSentAt,
    DateTimeOffset? LastEmailAttemptAt,
    string? LastEmailError,
    int ResendCount,
    string AttendanceStatus,
    string? AttendanceSource,
    DateTimeOffset? FirstJoinAt,
    DateTimeOffset? LastLeaveAt,
    int? TotalDurationSeconds,
    int JoinCount,
    DateTimeOffset? AttendanceSyncedAt,
    string? AttendanceOverrideReason,
    string? AttendanceOverrideBy,
    DateTimeOffset? AttendanceOverrideAt,
    DateTimeOffset? CancelledAt,
    string? CancelledReason,
    DateTimeOffset? AnonymisedAt,
    DateTimeOffset CreatedAt);

public sealed record WebinarMessageView(
    string Id,
    string? RegistrationId,
    string Kind,
    string ToEmail,
    string? Subject,
    string Status,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? SentAt,
    string? LastError,
    string RequestedBy,
    DateTimeOffset CreatedAt);

public sealed record WebinarSegmentView(
    string Id,
    string? RegistrationId,
    string? DisplayName,
    string? Email,
    DateTimeOffset? JoinAt,
    DateTimeOffset? LeaveAt,
    int DurationSeconds,
    string MatchedBy,
    string? ZoomInstanceUuid,
    DateTimeOffset SyncedAt);

public sealed record WebinarRegistrantDetail(
    WebinarRegistrantView Registration,
    IReadOnlyList<WebinarMessageView> Messages,
    IReadOnlyList<WebinarSegmentView> Segments);

public sealed record WebinarAttendanceCorrection(string? Status, string? Reason);

public sealed record WebinarReasonRequest(string? Reason);

public sealed record WebinarAuditView(string Id, DateTimeOffset OccurredAt, string ActorName, string Action, string Details);

public sealed record WebinarSyncResult(string Status, string Message, int Matched, int Unmatched, int Attended, int NotAttended, int Unverified);

/// <summary>Per-webinar report (brief section 5.1).</summary>
public sealed record WebinarReport(
    string WebinarId,
    string Title,
    DateTimeOffset StartsAt,
    string Phase,
    string ZoomMode,
    bool AttendanceTrackingLimited,
    int Registrations,
    int Confirmed,
    int Attended,
    int NoShow,
    int Unverified,
    int AwaitingAttendance,
    int Cancelled,
    double? ShowUpRate,
    int ShowUpDenominator,
    long TotalDurationSeconds,
    int? AverageDurationSeconds,
    int DurationKnownFor,
    int EmailSent,
    int EmailFailed,
    int EmailPending,
    DateTimeOffset? LastDeliveryAttemptAt,
    string AttendanceSyncStatus,
    DateTimeOffset? AttendanceSyncedAt,
    int UnmatchedParticipants,
    IReadOnlyList<WebinarFunnelStep> Funnel,
    IReadOnlyList<WebinarBreakdownRow> ByProfession,
    IReadOnlyList<WebinarBreakdownRow> ByCountry,
    IReadOnlyList<WebinarBreakdownRow> BySource,
    int PublicLinkOpened = 0,
    int PublicLinkAttended = 0);

public sealed record WebinarFunnelStep(string Label, int Count, double? PercentOfRegistrations);

public sealed record WebinarBreakdownRow(string Label, int Registrations, int Attended);

public sealed record WebinarReportFilter(
    string? WebinarId,
    DateTimeOffset? From,
    DateTimeOffset? To,
    string? EventStatus,
    string? Country,
    string? Profession,
    string? RegistrationStatus,
    string? AttendanceStatus,
    string? Search);

public sealed record WebinarReportsSummary(
    IReadOnlyList<WebinarReport> Events,
    int Registrations,
    int Confirmed,
    int Attended,
    int NoShow,
    int Unverified,
    double? ShowUpRate,
    IReadOnlyList<WebinarFunnelStep> Funnel);

// ── Public ────────────────────────────────────────────────────────────────

public sealed record WebinarPublicCard(
    string Slug,
    string Title,
    string? Subtitle,
    string PresenterName,
    string? PresenterTitle,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int DurationMinutes,
    string TimeZoneId,
    string TimeZoneLabel,
    string LocalStartText,
    string Summary,
    string? PosterUrl,
    string? PosterAltText,
    bool IsFeatured,
    string Phase,
    string RegistrationState,
    DateTimeOffset? RegistrationOpensAt,
    bool HasReplay);

public sealed record WebinarFormConfig(
    string PhoneField,
    string ProfessionField,
    string CountryField,
    IReadOnlyList<string> Professions,
    string PrivacyNotice,
    string PrivacyPolicyUrl,
    string MarketingConsentLabel,
    string FormToken);

public sealed record WebinarPublicDetail(
    WebinarPublicCard Card,
    string DescriptionMarkup,
    string AgendaMarkup,
    string? Audience,
    IReadOnlyList<string> Professions,
    string Language,
    string? PresenterBio,
    string? SpeakerPhotoUrl,
    IReadOnlyList<string> Conversions,
    string? RecordingUrl,
    string? ResourcesMarkup,
    string SupportEmail,
    string CalendarUrl,
    WebinarFormConfig? Form,
    bool IsPreview);

public sealed record WebinarRegisterRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    string? Phone,
    string? Profession,
    string? Country,
    bool MarketingConsent,
    bool PrivacyAccepted,
    string? Source,
    string? SourceCampaign,
    string? FormToken,
    string? Website);

public sealed record WebinarRegisterResult(
    string Outcome,
    string RegistrationStatus,
    string Title,
    string Message,
    DateTimeOffset StartsAt,
    string TimeZoneId,
    string WhenText,
    bool CanResend);

public sealed record WebinarResendRequest(string? Email, string? FormToken, string? Website);

// ── Candidate account ─────────────────────────────────────────────────────

public sealed record MyWebinarRegistration(
    string Id,
    string Status,
    string? AttendanceStatus,
    string EmailStatus,
    bool CanJoin,
    DateTimeOffset JoinOpensAt,
    DateTimeOffset JoinClosesAt,
    DateTimeOffset RegisteredAt);

public sealed record MyWebinarItem(WebinarPublicCard Webinar, MyWebinarRegistration? Registration);

public sealed record MyWebinars(
    IReadOnlyList<MyWebinarItem> Upcoming,
    IReadOnlyList<MyWebinarItem> Past,
    IReadOnlyList<MyWebinarItem> Registered,
    bool EmailVerified);

public sealed record MyWebinarJoin(string Url);

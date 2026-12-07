using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

// ─────────────────────────────────────────────────────────────────────────────
// Mock Examination Centre (owner brief v1.0, 07 Dec 2026; docs/MOCK-EXAM-CENTRE-2026-12-07.md).
// A dedicated, commercial, computer-based full-mock product with its own entitlement ledger,
// exclusive content pool, sittings, human assessment queues, mentor bookings and one canonical
// result record per sitting. Nothing here touches practice, free-practice or subscription credits.
// ─────────────────────────────────────────────────────────────────────────────

public static class MockExamEntitlementKinds
{
    /// <summary>One complete four-sub-test Mock with the default routes (Standard Writing + Live Virtual Patient).</summary>
    public const string FullMock = "full_mock";
    /// <summary>Premium upgrade for ONE Mock: Writing personally assessed by Dr Ahmed Hesham (24 h).</summary>
    public const string WritingPersonal = "writing_personal";
    /// <summary>Premium upgrade for ONE Mock: Speaking with a real mentor (calendar booking + Zoom).</summary>
    public const string SpeakingMentor = "speaking_mentor";

    public static readonly IReadOnlyList<string> All = [FullMock, WritingPersonal, SpeakingMentor];

    public static bool IsKnown(string? kind) => kind is FullMock or WritingPersonal or SpeakingMentor;
}

public static class MockExamUseStates
{
    public const string Reserved = "reserved";
    public const string Consumed = "consumed";
    public const string Released = "released";
    public const string Forfeited = "forfeited";
    public const string Invalidated = "invalidated";

    /// <summary>States that occupy a unit of the lot (everything except a released reservation).</summary>
    public static readonly IReadOnlyList<string> Occupying = [Reserved, Consumed, Forfeited, Invalidated];
}

public static class MockExamSetStatuses
{
    public const string Draft = "draft";
    public const string Review = "review";
    public const string Approved = "approved";
    public const string Published = "published";
    public const string Retired = "retired";
}

public static class MockExamRoutes
{
    public const string WritingStandard = "standard";
    public const string WritingPersonal = "personal";
    public const string SpeakingVirtual = "virtual";
    public const string SpeakingMentor = "mentor";
}

public static class MockExamComponents
{
    public const string Listening = "listening";
    public const string Reading = "reading";
    public const string Writing = "writing";
    public const string Speaking = "speaking";

    public static readonly IReadOnlyList<string> Ordered = [Listening, Reading, Writing, Speaking];
}

public static class MockExamSittingStates
{
    /// <summary>Routes chosen and entitlements reserved; no timed component has started.</summary>
    public const string Selected = "selected";
    /// <summary>The timed sequence (L→R→W, then virtual Speaking) is running.</summary>
    public const string InProgress = "in_progress";
    /// <summary>LRW done; the real-mentor Speaking appointment is pending.</summary>
    public const string AwaitingSpeaking = "awaiting_speaking";
    /// <summary>Every component is finished; at least one score is still being assessed.</summary>
    public const string AwaitingResults = "awaiting_results";
    /// <summary>All four valid scores are published (full statement).</summary>
    public const string Published = "published";
    /// <summary>Terminally closed without a Speaking score (forfeited / no-show); incomplete summary only.</summary>
    public const string Incomplete = "incomplete";
    /// <summary>Compromised by a confirmed platform failure; never shown as a result.</summary>
    public const string Invalidated = "invalidated";
    /// <summary>Released before any timed component began (reservation returned).</summary>
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> Active = [Selected, InProgress, AwaitingSpeaking, AwaitingResults];
    public static readonly IReadOnlyList<string> Terminal = [Published, Incomplete, Invalidated, Cancelled];

    public static bool IsTerminal(string? state) => state is Published or Incomplete or Invalidated or Cancelled;
}

public static class MockExamSectionStates
{
    public const string Locked = "locked";
    public const string Ready = "ready";
    public const string InProgress = "in_progress";
    /// <summary>Submitted; the score is being produced (automatic or human).</summary>
    public const string Assessing = "assessing";
    public const string Scored = "scored";
    public const string Forfeited = "forfeited";
    /// <summary>The session did not complete (failure / no-show / incomplete); never scored automatically.</summary>
    public const string NotCompleted = "not_completed";
}

public static class MockExamAssessmentStates
{
    public const string Pending = "pending";
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Cancelled = "cancelled";
}

public static class MockExamBookingStatuses
{
    public const string Confirmed = "confirmed";
    public const string Completed = "completed";
    public const string NoShow = "no_show";
    public const string Incomplete = "incomplete";
    public const string Forfeited = "forfeited";
    /// <summary>Ended by the mentor/platform side (mentor unavailable, Zoom failure); rebooked without charge.</summary>
    public const string CancelledPlatform = "cancelled_platform";

    public static readonly IReadOnlyList<string> Blocking = [Confirmed];
}

public static class MockExamResultStatuses
{
    public const string Partial = "partial";
    public const string Complete = "complete";
    public const string Incomplete = "incomplete";
}

public static class MockExamMessageStatuses
{
    public const string Queued = "queued";
    public const string Sending = "sending";
    public const string Sent = "sent";
    public const string Failed = "failed";
}

/// <summary>A grant of Mock Exam Centre units (order, admin grant or platform-failure restoration).</summary>
[Index(nameof(UserId), nameof(Kind))]
[Index(nameof(SourceReference), IsUnique = true)]
[Index(nameof(QuoteId))]
public class MockExamEntitlementLot
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(32)]
    public string Kind { get; set; } = MockExamEntitlementKinds.FullMock;

    public int Quantity { get; set; }

    /// <summary>order | admin_grant | restoration</summary>
    [MaxLength(32)]
    public string Source { get; set; } = "order";

    /// <summary>Idempotency key of the grant (unique): order:{quoteId}:{code}:{kind}, admin:{id}, restore:{sittingId}:{kind}.</summary>
    [MaxLength(200)]
    public string SourceReference { get; set; } = default!;

    [MaxLength(64)]
    public string? ProductCode { get; set; }

    [MaxLength(200)]
    public string? ProductName { get; set; }

    /// <summary>The price paid for one product unit on the order (snapshot; never re-read from the catalogue).</summary>
    [Column(TypeName = "numeric(12,2)")]
    public decimal? UnitPricePaid { get; set; }

    [MaxLength(8)]
    public string? Currency { get; set; }

    [MaxLength(64)]
    public string? QuoteId { get; set; }

    [MaxLength(128)]
    public string? PaymentReference { get; set; }

    /// <summary>The purchased terms (counts, validity, professions, catalogue version) frozen at grant time.</summary>
    public string TermsJson { get; set; } = "{}";

    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? ReversedAt { get; set; }

    [MaxLength(128)]
    public string? ReversalReference { get; set; }

    [MaxLength(64)]
    public string? RestoredForSittingId { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = "system";

    [MaxLength(500)]
    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>One unit of a lot held by one sitting (reserved at selection, consumed at the first timed start).</summary>
[Index(nameof(UserId), nameof(State))]
[Index(nameof(LotId))]
[Index(nameof(SittingId), nameof(Kind), IsUnique = true)]
public class MockExamEntitlementUse
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string LotId { get; set; } = default!;

    [MaxLength(32)]
    public string Kind { get; set; } = default!;

    [MaxLength(64)]
    public string SittingId { get; set; } = default!;

    [MaxLength(16)]
    public string State { get; set; } = MockExamUseStates.Reserved;

    public DateTimeOffset ReservedAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }

    [MaxLength(300)]
    public string? Reason { get; set; }
}

/// <summary>An immutable version of one exclusive Mock exam set (Draft → Review → Approved → Published → Retired).</summary>
[Index(nameof(Code), nameof(Version), IsUnique = true)]
[Index(nameof(Status))]
[Index(nameof(ContentHash))]
public class MockExamSet
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string Code { get; set; } = default!;

    public int Version { get; set; } = 1;

    [MaxLength(200)]
    public string Title { get; set; } = default!;

    [MaxLength(16)]
    public string Status { get; set; } = MockExamSetStatuses.Draft;

    /// <summary>Comma-separated profession ids this set serves.</summary>
    [MaxLength(512)]
    public string ProfessionsCsv { get; set; } = string.Empty;

    [MaxLength(64)]
    public string ListeningPaperId { get; set; } = default!;

    [MaxLength(64)]
    public string ReadingPaperId { get; set; } = default!;

    /// <summary>Per-profession forms: [{ profession, writingScenarioId, speakingMockSetId }].</summary>
    public string FormsJson { get; set; } = "[]";

    /// <summary>The full import manifest as received (rubrics, calibration, personas, provenance).</summary>
    public string ManifestJson { get; set; } = "{}";

    [MaxLength(64)]
    public string ScoringMappingVersion { get; set; } = default!;

    [MaxLength(256)]
    public string? CalibrationReference { get; set; }

    /// <summary>Last validation report (errors/warnings) produced by the server.</summary>
    public string ValidationJson { get; set; } = "{}";

    /// <summary>SHA-256 of the component identity (papers + forms); refuses duplicate sets.</summary>
    [MaxLength(64)]
    public string ContentHash { get; set; } = default!;

    /// <summary>The hidden Mocks bundle that runs this set's Listening and Reading (created at publish).</summary>
    [MaxLength(64)]
    public string? MockBundleId { get; set; }

    [MaxLength(64)]
    public string? ListeningBundleSectionId { get; set; }

    [MaxLength(64)]
    public string? ReadingBundleSectionId { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }

    [MaxLength(64)]
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
}

/// <summary>One full Mock taken by one candidate (the "attempt").</summary>
[Index(nameof(UserId), nameof(State))]
[Index(nameof(Reference), IsUnique = true)]
[Index(nameof(State), nameof(UpdatedAt))]
[Index(nameof(MockAttemptId))]
public class MockExamSitting
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>Candidate-facing Mock reference, e.g. MX-7K3P9Q.</summary>
    [MaxLength(16)]
    public string Reference { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(32)]
    public string Profession { get; set; } = default!;

    [MaxLength(64)]
    public string? TargetCountry { get; set; }

    [MaxLength(64)]
    public string SetId { get; set; } = default!;

    [MaxLength(64)]
    public string SetCode { get; set; } = default!;

    public int SetVersion { get; set; }

    public Guid? WritingScenarioId { get; set; }

    [MaxLength(64)]
    public string? SpeakingMockSetId { get; set; }

    [MaxLength(16)]
    public string WritingRoute { get; set; } = MockExamRoutes.WritingStandard;

    [MaxLength(16)]
    public string SpeakingRoute { get; set; } = MockExamRoutes.SpeakingVirtual;

    [MaxLength(24)]
    public string State { get; set; } = MockExamSittingStates.Selected;

    /// <summary>The hidden Mocks attempt that carries the Listening and Reading sections.</summary>
    [MaxLength(64)]
    public string? MockAttemptId { get; set; }

    [MaxLength(64)]
    public string? CandidateTimezone { get; set; }

    public DateTimeOffset? EquipmentCheckedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? LrwCompletedAt { get; set; }
    public DateTimeOffset? SpeakingCompletedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Latest moment the timed sequence may begin (package completion window).</summary>
    public DateTimeOffset? StartBy { get; set; }

    public DateTimeOffset? InvalidatedAt { get; set; }

    [MaxLength(64)]
    public string? InvalidatedBy { get; set; }

    [MaxLength(1000)]
    public string? InvalidationReason { get; set; }

    [MaxLength(64)]
    public string? RestoredFromSittingId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One component (Listening, Reading, Writing or Speaking) of a sitting.</summary>
[Index(nameof(SittingId), nameof(Component), IsUnique = true)]
[Index(nameof(UserId), nameof(State))]
[Index(nameof(ContentAttemptId))]
[Index(nameof(WritingSubmissionId))]
[Index(nameof(State), nameof(DeadlineAt))]
public class MockExamSection
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string SittingId { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(16)]
    public string Component { get; set; } = default!;

    public int SequenceOrder { get; set; }

    [MaxLength(16)]
    public string? Route { get; set; }

    [MaxLength(24)]
    public string State { get; set; } = MockExamSectionStates.Locked;

    [MaxLength(64)]
    public string? ContentPaperId { get; set; }

    /// <summary>Listening/Reading: the hidden Mocks section attempt that binds the paper attempt.</summary>
    [MaxLength(64)]
    public string? MockSectionAttemptId { get; set; }

    /// <summary>Listening/Reading paper attempt id, or the Speaking exam session id.</summary>
    [MaxLength(64)]
    public string? ContentAttemptId { get; set; }

    public Guid? WritingSubmissionId { get; set; }

    /// <summary>Writing: server-side autosaved letter (the authoritative copy).</summary>
    public string? ResponseText { get; set; }

    public int ResponseRevision { get; set; }
    public DateTimeOffset? ResponseSavedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>Writing: end of the 5-minute reading phase.</summary>
    public DateTimeOffset? ReadingEndsAt { get; set; }

    public DateTimeOffset? DeadlineAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }

    [MaxLength(24)]
    public string? SubmitTrigger { get; set; }

    public int? RawScore { get; set; }
    public int? RawMax { get; set; }
    public int? ScaledScore { get; set; }

    [MaxLength(8)]
    public string? Grade { get; set; }

    [MaxLength(64)]
    public string? ScoreSource { get; set; }

    [MaxLength(128)]
    public string? ScoringVersion { get; set; }

    public DateTimeOffset? AssessmentDueAt { get; set; }
    public DateTimeOffset? ScoredAt { get; set; }

    [MaxLength(500)]
    public string? FailureReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A human assessment: personal Writing (Dr Ahmed Hesham) or real-mentor Speaking.</summary>
[Index(nameof(SittingId), nameof(Component), IsUnique = true)]
[Index(nameof(State), nameof(DueAt))]
[Index(nameof(AssessorUserId), nameof(State))]
public class MockExamAssessment
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string SittingId { get; set; } = default!;

    [MaxLength(64)]
    public string SectionId { get; set; } = default!;

    [MaxLength(64)]
    public string CandidateUserId { get; set; } = default!;

    [MaxLength(16)]
    public string Component { get; set; } = default!;

    [MaxLength(16)]
    public string Route { get; set; } = default!;

    [MaxLength(16)]
    public string State { get; set; } = MockExamAssessmentStates.Pending;

    [MaxLength(64)]
    public string? AssessorUserId { get; set; }

    /// <summary>Writing: letter submission time. Speaking: confirmed session completion time.</summary>
    public DateTimeOffset SubmittedAt { get; set; }

    public DateTimeOffset DueAt { get; set; }

    public string CriterionScoresJson { get; set; } = "{}";

    public int? ScaledScore { get; set; }

    [MaxLength(8)]
    public string? Grade { get; set; }

    public string? WrittenFeedback { get; set; }

    [MaxLength(64)]
    public string? VoiceMediaAssetId { get; set; }

    public int? VoiceDurationSeconds { get; set; }

    [MaxLength(64)]
    public string? DocumentMediaAssetId { get; set; }

    public DateTimeOffset? DraftSavedAt { get; set; }

    [MaxLength(64)]
    public string? DraftSavedBy { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    [MaxLength(64)]
    public string? PublishedBy { get; set; }

    public DateTimeOffset? OverdueEscalatedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A real Speaking mentor enrolled for Mock Exams. Availability lives on the tutor profile.</summary>
[Index(nameof(ExpertUserId), IsUnique = true)]
[Index(nameof(TutorProfileId))]
public class MockExamMentor
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ExpertUserId { get; set; } = default!;

    /// <summary>The PrivateSpeaking tutor profile whose availability rules and blocked times are used.</summary>
    [MaxLength(64)]
    public string TutorProfileId { get; set; } = default!;

    [MaxLength(200)]
    public string DisplayName { get; set; } = default!;

    [MaxLength(512)]
    public string ProfessionsCsv { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A real-mentor Speaking appointment (one live booking per sitting at a time).</summary>
[Index(nameof(SittingId))]
[Index(nameof(MentorId), nameof(StartUtc))]
[Index(nameof(Status), nameof(StartUtc))]
[Index(nameof(TutorProfileId), nameof(StartUtc))]
public class MockExamBooking
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string SittingId { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string MentorId { get; set; } = default!;

    [MaxLength(64)]
    public string MentorUserId { get; set; } = default!;

    [MaxLength(64)]
    public string TutorProfileId { get; set; } = default!;

    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset EndUtc { get; set; }

    [MaxLength(64)]
    public string CandidateTimezone { get; set; } = "UTC";

    [MaxLength(24)]
    public string Status { get; set; } = MockExamBookingStatuses.Confirmed;

    public int RescheduleCount { get; set; }

    [MaxLength(32)]
    public string PolicyVersion { get; set; } = default!;

    public DateTimeOffset PolicyAcceptedAt { get; set; }

    [MaxLength(64)]
    public string? ZoomMeetingId { get; set; }

    [MaxLength(1024)]
    public string? ZoomJoinUrl { get; set; }

    [MaxLength(2048)]
    public string? ZoomStartUrl { get; set; }

    [MaxLength(64)]
    public string? ZoomPassword { get; set; }

    [MaxLength(16)]
    public string ZoomStatus { get; set; } = "pending";

    [MaxLength(500)]
    public string? ZoomError { get; set; }

    public int ZoomAttempts { get; set; }

    public DateTimeOffset? CompletionConfirmedAt { get; set; }

    [MaxLength(64)]
    public string? CompletionConfirmedBy { get; set; }

    [MaxLength(128)]
    public string RemindersSent { get; set; } = string.Empty;

    public DateTimeOffset? ForfeitedAt { get; set; }

    [MaxLength(64)]
    public string? ReplacedByBookingId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>The one canonical result record of a sitting; dashboard, PDF and email all read it.</summary>
[Index(nameof(SittingId), IsUnique = true)]
[Index(nameof(UserId), nameof(UpdatedAt))]
public class MockExamResult
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string SittingId { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(16)]
    public string Reference { get; set; } = default!;

    [MaxLength(32)]
    public string Profession { get; set; } = default!;

    [MaxLength(64)]
    public string? TargetCountry { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = MockExamResultStatuses.Partial;

    public int? ListeningRaw { get; set; }
    public int? ListeningScaled { get; set; }
    [MaxLength(8)]
    public string? ListeningGrade { get; set; }

    public int? ReadingRaw { get; set; }
    public int? ReadingScaled { get; set; }
    [MaxLength(8)]
    public string? ReadingGrade { get; set; }

    public int? WritingScaled { get; set; }
    [MaxLength(8)]
    public string? WritingGrade { get; set; }

    public int? SpeakingScaled { get; set; }
    [MaxLength(8)]
    public string? SpeakingGrade { get; set; }

    [MaxLength(16)]
    public string WritingRoute { get; set; } = default!;

    [MaxLength(16)]
    public string SpeakingRoute { get; set; } = default!;

    /// <summary>Speaking status when it has no score (forfeited / not completed).</summary>
    [MaxLength(24)]
    public string? SpeakingStatus { get; set; }

    /// <summary>Per-component scoring/calibration versions behind each score.</summary>
    public string ScoringVersionsJson { get; set; } = "{}";

    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }

    [MaxLength(16)]
    public string EmailStatus { get; set; } = "none";

    public DateTimeOffset? EmailSentAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Durable outbox for Mock Exam emails (booking notices, reminders, result email). Sent once per DedupeKey.</summary>
[Index(nameof(DedupeKey), IsUnique = true)]
[Index(nameof(Status), nameof(NextAttemptAt))]
[Index(nameof(SittingId))]
public class MockExamMessage
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string? SittingId { get; set; }

    [MaxLength(64)]
    public string? BookingId { get; set; }

    [MaxLength(48)]
    public string Kind { get; set; } = default!;

    [MaxLength(200)]
    public string DedupeKey { get; set; } = default!;

    [MaxLength(64)]
    public string? RecipientUserId { get; set; }

    [MaxLength(320)]
    public string ToEmail { get; set; } = default!;

    [MaxLength(300)]
    public string Subject { get; set; } = default!;

    public string PayloadJson { get; set; } = "{}";

    [MaxLength(16)]
    public string Status { get; set; } = MockExamMessageStatuses.Queued;

    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? ClaimedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }

    [MaxLength(1000)]
    public string? LastError { get; set; }

    [MaxLength(256)]
    public string? ProviderMessageId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Timeline of a sitting: server events, failures, recovery and admin actions.</summary>
[Index(nameof(SittingId), nameof(OccurredAt))]
[Index(nameof(Kind), nameof(OccurredAt))]
public class MockExamSittingEvent
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string SittingId { get; set; } = default!;

    [MaxLength(64)]
    public string Kind { get; set; } = default!;

    /// <summary>info | warning | error</summary>
    [MaxLength(16)]
    public string Severity { get; set; } = "info";

    [MaxLength(64)]
    public string? ActorId { get; set; }

    public string DetailsJson { get; set; } = "{}";

    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>Per-candidate Mock Exam acknowledgements (computer-based only).</summary>
public class MockExamCandidateProfile
{
    [Key]
    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    public DateTimeOffset? ComputerBasedAcknowledgedAt { get; set; }

    [MaxLength(32)]
    public string? AcknowledgementVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

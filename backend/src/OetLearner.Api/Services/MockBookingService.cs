using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Mocks;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services;

/// <summary>
/// Mocks V2 Wave 4 — Mock booking lifecycle.
/// Operates on the canonical <see cref="MockBooking"/> entity which uses
/// <see cref="MockBookingStatuses"/> string constants and includes Wave 6
/// live-room state + Zoom fields. Reminders (24h / 1h before
/// <c>ScheduledStartAt</c>) are emitted by a background worker that scans
/// upcoming bookings; this service only handles CRUD.
/// </summary>
public sealed class MockBookingService
{
    public static int MaxReschedulesPerBooking => OetLearner.Api.Services.TunableConfig.Tunables.EngagementMockMaxReschedules.Value;
    public static int MinLeadTimeHours => OetLearner.Api.Services.TunableConfig.Tunables.EngagementMockMinLeadHours.Value;

    private readonly LearnerDbContext _db;
    private readonly IHubContext<MockLiveRoomHub> _liveRoomHub;
    private readonly MockBookingZoomProvisioner _zoomProvisioner;

    public MockBookingService(
        LearnerDbContext db,
        IHubContext<MockLiveRoomHub> liveRoomHub,
        MockBookingZoomProvisioner zoomProvisioner)
    {
        _db = db;
        _liveRoomHub = liveRoomHub;
        _zoomProvisioner = zoomProvisioner;
    }

    public async Task<object> ListForUserAsync(string userId, CancellationToken ct)
    {
        var rows = await _db.MockBookings.AsNoTracking()
            .Include(x => x.MockBundle)
            .Where(x => x.UserId == userId && x.Status != MockBookingStatuses.Cancelled)
            .OrderBy(x => x.ScheduledStartAt)
            .ToListAsync(ct);
        return new
        {
            items = rows.Select(r => Project(r, isAdmin: false)).ToArray(),
            now = DateTimeOffset.UtcNow,
        };
    }

    public async Task<object> ListForAdminAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var query = _db.MockBookings.AsNoTracking()
            .Include(x => x.MockBundle)
            .AsQueryable();
        if (from.HasValue) query = query.Where(x => x.ScheduledStartAt >= from.Value);
        if (to.HasValue) query = query.Where(x => x.ScheduledStartAt <= to.Value);
        var rows = await query.OrderBy(x => x.ScheduledStartAt).ToListAsync(ct);
        return new { items = rows.Select(r => Project(r, isAdmin: true)).ToArray() };
    }

    public async Task<object> CreateAsync(string userId, MockBookingCreateRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.MockBundleId))
            throw ApiException.Validation("invalid_request", "mockBundleId is required.");
        if (request.ScheduledStartAt <= DateTimeOffset.UtcNow.AddHours(MinLeadTimeHours))
            throw ApiException.Validation("lead_time_too_short",
                $"Bookings must be at least {MinLeadTimeHours} hours in advance.");

        var bundle = await _db.MockBundles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.MockBundleId, ct)
            ?? throw ApiException.NotFound("bundle_not_found", "Mock bundle not found.");
        if (bundle.Status != ContentStatus.Published)
            throw ApiException.Validation("bundle_not_published", "Bundle must be published before booking.");
        if (await IsSpeakingBundleAsync(bundle.Id, ct))
            throw ApiException.Conflict(
                "canonical_speaking_booking_required",
                "Speaking bookings must use the tutor-calendar booking workflow.");

        var deliveryMode = string.IsNullOrWhiteSpace(request.DeliveryMode)
            ? MockDeliveryModes.Computer
            : (MockDeliveryModes.IsValid(request.DeliveryMode) ? request.DeliveryMode! : MockDeliveryModes.Computer);

        var now = DateTimeOffset.UtcNow;
        var booking = new MockBooking
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = userId,
            MockBundleId = bundle.Id,
            ScheduledStartAt = request.ScheduledStartAt.ToUniversalTime(),
            TimezoneIana = string.IsNullOrWhiteSpace(request.TimezoneIana) ? "UTC" : request.TimezoneIana!,
            Status = MockBookingStatuses.Scheduled,
            DeliveryMode = deliveryMode,
            ConsentToRecording = request.ConsentToRecording,
            LearnerNotes = request.LearnerNotes,
            LiveRoomState = MockLiveRoomStates.Waiting,
            ZoomStatus = MockBookingZoomStatuses.Pending,
            CreatedAt = now,
            UpdatedAt = now,
        };
        _db.MockBookings.Add(booking);
        MockBookingZoomProvisioner.QueueZoomCreateJob(_db, booking.Id);
        await _db.SaveChangesAsync(ct);
        return Project(booking, isAdmin: false, bundle);
    }

    public async Task<object> RescheduleAsync(string userId, string bookingId, MockBookingRescheduleRequest request, CancellationToken ct)
    {
        var booking = await _db.MockBookings
            .Include(x => x.MockBundle)
            .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId, ct)
            ?? throw ApiException.NotFound("booking_not_found", "Booking not found.");
        if (await IsSpeakingBundleAsync(booking.MockBundleId, ct))
            throw ApiException.Conflict(
                "canonical_speaking_booking_required",
                "Speaking rescheduling must use the tutor-calendar booking workflow.");
        if (IsTerminal(booking.Status))
            throw ApiException.Validation("booking_finalized", "This booking can no longer be rescheduled.");
        if (booking.RescheduleCount >= MaxReschedulesPerBooking)
            throw ApiException.Validation("reschedule_cap_reached",
                $"Bookings can be rescheduled up to {MaxReschedulesPerBooking} times.");
        if (request.ScheduledStartAt <= DateTimeOffset.UtcNow.AddHours(MinLeadTimeHours))
            throw ApiException.Validation("lead_time_too_short",
                $"Reschedule must land at least {MinLeadTimeHours} hours in the future.");

        booking.ScheduledStartAt = request.ScheduledStartAt.ToUniversalTime();
        if (!string.IsNullOrWhiteSpace(request.TimezoneIana)) booking.TimezoneIana = request.TimezoneIana!;
        booking.RescheduleCount++;
        booking.UpdatedAt = DateTimeOffset.UtcNow;
        // Re-provision the Zoom meeting for the new time.
        if (booking.ZoomStatus is not null)
        {
            booking.ZoomStatus = MockBookingZoomStatuses.Pending;
            MockBookingZoomProvisioner.QueueZoomCreateJob(_db, booking.Id);
        }
        await _db.SaveChangesAsync(ct);
        return Project(booking, isAdmin: false);
    }

    public async Task<object> CancelAsync(string userId, string bookingId, CancellationToken ct)
    {
        var booking = await _db.MockBookings
            .Include(x => x.MockBundle)
            .FirstOrDefaultAsync(x => x.Id == bookingId && x.UserId == userId, ct)
            ?? throw ApiException.NotFound("booking_not_found", "Booking not found.");
        if (await IsSpeakingBundleAsync(booking.MockBundleId, ct))
            throw ApiException.Conflict(
                "canonical_speaking_booking_required",
                "Speaking cancellation must use the canonical booking workflow.");
        if (booking.Status == MockBookingStatuses.Completed || booking.Status == MockBookingStatuses.Cancelled)
        {
            return Project(booking, isAdmin: false);
        }
        booking.Status = MockBookingStatuses.Cancelled;
        booking.CancelledAt = DateTimeOffset.UtcNow;
        booking.UpdatedAt = booking.CancelledAt.Value;
        // Best-effort: a Zoom outage must never block a cancellation.
        await _zoomProvisioner.DeleteZoomMeetingBestEffortAsync(booking, ct);
        await _db.SaveChangesAsync(ct);
        return Project(booking, isAdmin: false);
    }

    public async Task<object> AssignStaffAsync(string adminId, string bookingId, MockBookingAssignmentRequest request, CancellationToken ct)
    {
        var booking = await _db.MockBookings.FirstOrDefaultAsync(x => x.Id == bookingId, ct)
            ?? throw ApiException.NotFound("booking_not_found", "Booking not found.");
        if (await IsSpeakingBundleAsync(booking.MockBundleId, ct))
            throw ApiException.Conflict(
                "canonical_speaking_booking_required",
                "Speaking tutor assignment must use the canonical private-speaking tutor calendar.");
        if (request.AssignedTutorId is not null) booking.AssignedTutorId = request.AssignedTutorId;
        if (request.AssignedInterlocutorId is not null) booking.AssignedInterlocutorId = request.AssignedInterlocutorId;
        if (!string.IsNullOrWhiteSpace(request.Status) && MockBookingStatuses.IsValid(request.Status))
        {
            booking.Status = request.Status!;
        }
        booking.UpdatedAt = DateTimeOffset.UtcNow;
        _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = booking.UpdatedAt,
            ActorId = adminId,
            ActorName = adminId,
            Action = "mock_booking_assigned",
            ResourceType = "MockBooking",
            ResourceId = booking.Id,
            Details = JsonSupport.Serialize(new { request.AssignedTutorId, request.AssignedInterlocutorId, request.Status }),
        });
        await _db.SaveChangesAsync(ct);
        return Project(booking, isAdmin: true);
    }

    /// <summary>
    /// Mocks V2 Wave 6 — transition the live-room state for a Speaking mock.
    /// Allowed transitions enforced server-side.
    /// </summary>
    public async Task<object> TransitionLiveRoomAsync(
        string actorId,
        string actorRole,
        bool isAdmin,
        string bookingId,
        LiveRoomTransitionRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.TargetState))
            throw ApiException.Validation("invalid_state", "Unknown live-room state.");

        var targetState = request.TargetState.Trim().ToLowerInvariant();
        if (!MockLiveRoomStates.IsValid(targetState))
            throw ApiException.Validation("invalid_state", "Unknown live-room state.");

        var clientTransitionId = string.IsNullOrWhiteSpace(request.ClientTransitionId)
            ? null
            : request.ClientTransitionId.Trim();
        if (clientTransitionId?.Length > 96)
        {
            throw ApiException.Validation("client_transition_id_too_long", "clientTransitionId must be 96 characters or fewer.");
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason?.Length > 512)
        {
            throw ApiException.Validation("transition_reason_too_long", "reason must be 512 characters or fewer.");
        }

        var booking = await _db.MockBookings.Include(x => x.MockBundle).FirstOrDefaultAsync(x => x.Id == bookingId, ct)
            ?? throw ApiException.NotFound("booking_not_found", "Booking not found.");

        if (!string.IsNullOrWhiteSpace(booking.TutorProfileId))
        {
            throw ApiException.Conflict(
                "livekit_required",
                "Tutor Speaking bookings use the canonical LiveKit room lifecycle.");
        }

        var isAssignedExpert = booking.AssignedTutorId == actorId || booking.AssignedInterlocutorId == actorId;
        var isOwnerLearner = booking.UserId == actorId;
        if (!isAdmin && !isOwnerLearner && !isAssignedExpert)
            throw ApiException.Forbidden("forbidden", "You cannot transition this booking.");
        var canViewStaffProjection = isAdmin || isAssignedExpert;

        if (clientTransitionId is not null)
        {
            var duplicate = await _db.MockLiveRoomTransitions.AsNoTracking().AnyAsync(x =>
                x.BookingId == booking.Id && x.ClientTransitionId == clientTransitionId, ct);
            if (duplicate)
            {
                return Project(booking, isAdmin: canViewStaffProjection);
            }
        }

        if (string.Equals(booking.LiveRoomState, targetState, StringComparison.OrdinalIgnoreCase))
        {
            return Project(booking, isAdmin: canViewStaffProjection);
        }

        if (IsTerminal(booking.Status))
        {
            throw ApiException.Validation("booking_finalized", "This booking can no longer be transitioned.");
        }

        var canControlRoom = isAdmin || isAssignedExpert;
        var learnerCanCompleteSubmittedRecording = isOwnerLearner && booking.RecordingFinalizedAt is not null;

        // Only forward transitions are allowed; terminal adjudication stays with admin or assigned experts.
        var current = booking.LiveRoomState;
        var allowed = (current, targetState) switch
        {
            (MockLiveRoomStates.Waiting, MockLiveRoomStates.InProgress) => true,
            (MockLiveRoomStates.InProgress, MockLiveRoomStates.Completed) => canControlRoom || learnerCanCompleteSubmittedRecording,
            (MockLiveRoomStates.Waiting, MockLiveRoomStates.TutorNoShow) => isAdmin,
            (MockLiveRoomStates.InProgress, MockLiveRoomStates.TutorNoShow) => isAdmin,
            (MockLiveRoomStates.Waiting, MockLiveRoomStates.LearnerNoShow) => canControlRoom,
            (MockLiveRoomStates.InProgress, MockLiveRoomStates.LearnerNoShow) => canControlRoom,
            _ => false,
        };
        if (!allowed) throw ApiException.Validation("invalid_transition", $"Cannot move from {current} to {targetState}.");

        var now = DateTimeOffset.UtcNow;
        var nextVersion = booking.LiveRoomTransitionVersion + 1;
        booking.LiveRoomState = targetState;
        if (targetState == MockLiveRoomStates.InProgress) booking.Status = MockBookingStatuses.InProgress;
        if (targetState == MockLiveRoomStates.Completed)
        {
            booking.Status = MockBookingStatuses.Completed;
            booking.CompletedAt = now;
        }
        if (targetState == MockLiveRoomStates.TutorNoShow) booking.Status = MockBookingStatuses.TutorNoShow;
        if (targetState == MockLiveRoomStates.LearnerNoShow) booking.Status = MockBookingStatuses.LearnerNoShow;
        booking.LiveRoomTransitionVersion = nextVersion;
        booking.UpdatedAt = now;

        var transition = new MockLiveRoomTransition
        {
            Id = $"mlrt-{Guid.NewGuid():N}",
            BookingId = booking.Id,
            ActorId = actorId,
            ActorRole = actorRole,
            FromState = current,
            ToState = targetState,
            Reason = reason,
            ClientTransitionId = clientTransitionId,
            TransitionVersion = nextVersion,
            OccurredAt = now,
            MetadataJson = JsonSupport.Serialize(new { booking.MockAttemptId, booking.MockBundleId })
        };
        _db.MockLiveRoomTransitions.Add(transition);
        _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = actorId,
            ActorName = actorId,
            Action = "mock_live_room_transitioned",
            ResourceType = "MockBooking",
            ResourceId = booking.Id,
            Details = JsonSupport.Serialize(new { current, targetState, actorRole, transitionVersion = nextVersion })
        });
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (clientTransitionId is not null)
        {
            _db.ChangeTracker.Clear();
            var duplicate = await _db.MockLiveRoomTransitions.AsNoTracking().AnyAsync(x =>
                x.BookingId == bookingId && x.ClientTransitionId == clientTransitionId, ct);
            if (!duplicate)
            {
                throw;
            }

            var existing = await _db.MockBookings.AsNoTracking().Include(x => x.MockBundle)
                .FirstOrDefaultAsync(x => x.Id == bookingId, ct)
                ?? throw ApiException.NotFound("booking_not_found", "Booking not found.");
            return Project(existing, isAdmin: canViewStaffProjection);
        }

        await _liveRoomHub.Clients.Group(MockLiveRoomHub.BookingGroup(booking.Id)).SendAsync(
            MockLiveRoomHub.LiveRoomStateChangedEvent,
            MockLiveRoomStateChanged.From(booking, current, actorRole, transition.Reason, now),
            ct);

        return Project(booking, isAdmin: canViewStaffProjection);
    }

    /// <summary>
    /// Mocks V2 Wave 6 — fetch a single booking, projected for the requesting
    /// learner. Owner-or-assigned-staff only; tutor identity, Zoom start URL,
    /// and the interlocutor card are excluded by <see cref="Project"/>.
    /// </summary>
    public async Task<object> GetForUserAsync(string userId, string bookingId, CancellationToken ct)
    {
        var booking = await _db.MockBookings.AsNoTracking()
            .Include(x => x.MockBundle!).ThenInclude(b => b.Sections)
            .FirstOrDefaultAsync(x => x.Id == bookingId, ct)
            ?? throw ApiException.NotFound("booking_not_found", "Booking not found.");
        if (booking.UserId != userId)
        {
            throw ApiException.Forbidden("forbidden", "You cannot view this booking.");
        }
        var projection = (Dictionary<string, object?>)Project(booking, isAdmin: false);
        await AddSpeakingContentAsync(projection, booking, includeInterlocutorCard: false, includeSpeakingPaperId: false, ct);
        return projection;
    }

    /// <summary>
    /// Mocks V2 Wave 6 — fetch a single booking with the full tutor-side
    /// projection including the interlocutor card content lifted from the
    /// bound Speaking <see cref="ContentPaper"/>. Caller must be admin or the
    /// assigned tutor / interlocutor; learners are refused even if they own
    /// the booking, because this projection exposes tutor-only fields.
    /// </summary>
    public async Task<object> GetForExpertAsync(string actorId, bool isAdmin, string bookingId, CancellationToken ct)
    {
        var booking = await _db.MockBookings.AsNoTracking()
            .Include(x => x.MockBundle!).ThenInclude(b => b!.Sections)
            .FirstOrDefaultAsync(x => x.Id == bookingId, ct)
            ?? throw ApiException.NotFound("booking_not_found", "Booking not found.");
        if (!isAdmin && booking.AssignedTutorId != actorId && booking.AssignedInterlocutorId != actorId)
        {
            throw ApiException.Forbidden("forbidden", "You are not assigned to this booking.");
        }

        var projection = (Dictionary<string, object?>)Project(booking, isAdmin: true);

        // Embed the speaking interlocutor card content from the bound speaking
        // section, if any. This payload is tutor-only — the learner-side
        // projection deliberately omits it.
        await AddSpeakingContentAsync(projection, booking, includeInterlocutorCard: true, includeSpeakingPaperId: true, ct);

        return projection;
    }

    private async Task AddSpeakingContentAsync(
        Dictionary<string, object?> projection,
        MockBooking booking,
        bool includeInterlocutorCard,
        bool includeSpeakingPaperId,
        CancellationToken ct)
    {
        var speakingSection = booking.MockBundle?.Sections
            .OrderBy(s => s.SectionOrder)
            .FirstOrDefault(s => string.Equals(s.SubtestCode, "speaking", StringComparison.OrdinalIgnoreCase));
        if (speakingSection is null)
        {
            return;
        }

        var paper = await _db.ContentPapers.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == speakingSection.ContentPaperId, ct);
        if (paper is null)
        {
            return;
        }

        var speakingContent = SpeakingContentStructure.BuildContentItemDetail(paper);
        if (!includeInterlocutorCard)
        {
            speakingContent.Remove("interlocutorCard");
            speakingContent.Remove("complianceNotes");
            speakingContent.Remove("sourceProvenance");
            // Emotion / Goal / Topic are never sent to learners (owner, 23 Sep 2026).
            speakingContent.Remove("patientEmotion");
            speakingContent.Remove("communicationGoal");
            speakingContent.Remove("clinicalTopic");
        }

        if (includeSpeakingPaperId)
        {
            projection["speakingPaperId"] = paper.Id;
        }
        projection["speakingContent"] = speakingContent;
    }

    private async Task<bool> IsSpeakingBundleAsync(string bundleId, CancellationToken ct)
    {
        if (await _db.MockBundles.AsNoTracking()
                .AnyAsync(bundle => bundle.Id == bundleId && bundle.SubtestCode == "speaking", ct))
        {
            return true;
        }

        return await _db.MockBundleSections.AsNoTracking()
            .AnyAsync(section => section.MockBundleId == bundleId && section.SubtestCode == "speaking", ct);
    }

    private static bool IsTerminal(string status) => status == MockBookingStatuses.Completed
        || status == MockBookingStatuses.Cancelled
        || status == MockBookingStatuses.LearnerNoShow
        || status == MockBookingStatuses.TutorNoShow;

    private static object Project(MockBooking b, bool isAdmin, MockBundle? bundle = null)
    {
        bundle ??= b.MockBundle;
        var baseObj = new Dictionary<string, object?>
        {
            ["id"] = b.Id,
            ["bookingId"] = b.Id,
            ["mockBundleId"] = b.MockBundleId,
            ["title"] = bundle?.Title ?? "Scheduled mock",
            ["mockBundleTitle"] = bundle?.Title,
            ["mockAttemptId"] = b.MockAttemptId,
            ["mockSectionId"] = b.MockSectionId,
            ["scheduledStartAt"] = b.ScheduledStartAt,
            ["timezoneIana"] = b.TimezoneIana,
            ["status"] = b.Status,
            ["liveRoomState"] = b.LiveRoomState,
            ["liveRoomTransitionVersion"] = b.LiveRoomTransitionVersion,
            ["deliveryMode"] = b.DeliveryMode,
            ["rescheduleCount"] = b.RescheduleCount,
            ["consentToRecording"] = b.ConsentToRecording,
            ["releasePolicy"] = bundle?.ReleasePolicy ?? MockReleasePolicies.Instant,
            ["createdAt"] = b.CreatedAt,
            ["updatedAt"] = b.UpdatedAt,
            ["completedAt"] = b.CompletedAt,
            ["cancelledAt"] = b.CancelledAt,
        };
        if (isAdmin)
        {
            baseObj["userId"] = b.UserId;
            baseObj["assignedTutorId"] = b.AssignedTutorId;
            baseObj["assignedInterlocutorId"] = b.AssignedInterlocutorId;
            baseObj["learnerNotes"] = b.LearnerNotes;
            baseObj["zoomMeetingId"] = b.ZoomMeetingId;
            // Gated: legacy rows stored the internal learner-room route in
            // ZoomJoinUrl; only surface real provisioned Zoom URLs here.
            baseObj["zoomJoinUrl"] = MockBookingPresentation.LearnerZoomJoinUrl(b);
            baseObj["zoomStartUrl"] = MockBookingPresentation.ExpertZoomStartUrl(b);
            baseObj["candidateCardVisible"] = true;
            baseObj["interlocutorCardVisible"] = true;
        }
        else
        {
            // Learner-facing: never expose start URL, password, or interlocutor
            // identity. joinUrl is always the in-app speaking-room route.
            baseObj["joinUrl"] = MockBookingPresentation.RoomRoute(b);
            baseObj["zoomJoinUrl"] = MockBookingPresentation.LearnerZoomJoinUrl(b);
            baseObj["candidateCardVisible"] = true;
            baseObj["interlocutorCardVisible"] = false;
        }
        return baseObj;
    }
}

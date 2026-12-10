using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.MockExams;

public sealed record MockExamBookRequest(string? MentorId, DateTimeOffset StartUtc, bool AcceptPolicy, string? PolicyVersion, string? Timezone);
public sealed record MockExamForfeitRequest(bool AcceptWarning, string? Confirm, string? PolicyVersion);
public sealed record MockExamMentorSlot(string MentorId, string MentorName, DateTimeOffset StartUtc, DateTimeOffset EndUtc);

/// <summary>
/// Speaking (brief sections 06-09): the Live Virtual Patient exam on the existing two-card engine, and the Real Speaking
/// Mentor route with mentor calendars, atomic slot reservation, Zoom, reminders, reschedule limits and forfeiture.
/// </summary>
public sealed partial class MockExamService
{
    private static readonly PrivateSpeakingBookingStatus[] BusyPrivateStatuses =
    [
        PrivateSpeakingBookingStatus.Reserved, PrivateSpeakingBookingStatus.PendingPayment, PrivateSpeakingBookingStatus.Confirmed,
        PrivateSpeakingBookingStatus.ZoomPending, PrivateSpeakingBookingStatus.ZoomCreated, PrivateSpeakingBookingStatus.InProgress,
    ];

    // ── Live Virtual Patient ────────────────────────────────────────────────────────────────────────────────────

    public async Task<object> StartVirtualSpeakingAsync(string userId, string sittingId, CancellationToken ct)
    {
        await SyncSittingAsync(sittingId, ct);
        await using var tx = await MockExamLedger.BeginUserLockAsync(db, userId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Speaking, ct);
        if (section.Route != MockExamRoutes.SpeakingVirtual)
            throw ApiException.Conflict("mock_exam_speaking_route", "This Mock uses a Real Speaking Mentor appointment.");
        if (sitting.State != MockExamSittingStates.AwaitingSpeaking || string.IsNullOrWhiteSpace(sitting.MockAttemptId))
            throw ApiException.Conflict("mock_exam_speaking_not_open", "Finish Listening, Reading and Writing first.");

        string examId;
        if (section.State == MockExamSectionStates.InProgress && !string.IsNullOrWhiteSpace(section.ContentAttemptId))
        {
            examId = section.ContentAttemptId;
        }
        else if (section.State == MockExamSectionStates.Ready)
        {
            var active = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.ActiveProfessionId).FirstOrDefaultAsync(ct);
            if (!string.Equals(active?.Trim(), sitting.Profession, StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.Conflict("mock_exam_profession_changed", "Your profession changed since this Mock started. Please contact support.");
            }

            var detail = await speakingExams.CreateExamAsync(userId,
                new CreateSpeakingExamRequest(SpeakingExamModes.Ai, sitting.SpeakingMockSetId, null, null, sitting.MockAttemptId, null), ct);
            examId = detail.ExamId;
            var now = DateTimeOffset.UtcNow;
            section.ContentAttemptId = examId;
            section.State = MockExamSectionStates.InProgress;
            section.StartedAt = now;
            section.UpdatedAt = now;
            AddEvent(sitting.Id, "speaking_virtual_started", "info", userId, new { examId });
            await db.SaveChangesAsync(ct);
        }
        else
        {
            throw ApiException.Conflict("mock_exam_section_not_open", "Speaking is already finished.");
        }

        if (tx is not null) await tx.CommitAsync(ct);
        return new
        {
            examId,
            launchRoute = $"/speaking/exam/{Uri.EscapeDataString(examId)}?examCentre=1&sittingId={Uri.EscapeDataString(sitting.Id)}&mockAttemptId={Uri.EscapeDataString(sitting.MockAttemptId!)}",
        };
    }

    private async Task SyncVirtualSpeakingAsync(MockExamSitting sitting, MockExamSection section, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(section.ContentAttemptId)) return;
        var exam = await db.SpeakingExamSessions.AsNoTracking()
            .Where(e => e.Id == section.ContentAttemptId)
            .Select(e => new { e.State, e.CompletedAt, e.CombinedScaledSnapshot })
            .FirstOrDefaultAsync(ct);
        if (exam is null) return;

        if (exam.State is SpeakingExamState.Cancelled or SpeakingExamState.Expired)
        {
            // A failed or partial session is never a completed Speaking result and earns no extra credit (section 06).
            section.State = MockExamSectionStates.NotCompleted;
            section.FailureReason = "The Speaking session ended before both role-plays were completed.";
            section.UpdatedAt = now;
            AddEvent(sitting.Id, "speaking_virtual_incomplete", "warning", null, new { state = exam.State.ToString() });
            return;
        }
        if (exam.State != SpeakingExamState.Completed) return;

        if (section.State == MockExamSectionStates.InProgress)
        {
            var completed = exam.CompletedAt ?? now;
            section.SubmittedAt = completed;
            section.AssessmentDueAt = completed.AddMinutes(Tunables.MockExamsVirtualSpeakingSlaMinutes.Value);
            section.State = MockExamSectionStates.Assessing;
            section.UpdatedAt = now;
            sitting.SpeakingCompletedAt ??= completed;
            AddEvent(sitting.Id, "speaking_virtual_completed", "info", null);
        }

        if (section.State == MockExamSectionStates.Assessing && exam.CombinedScaledSnapshot is { } scaled)
        {
            section.ScaledScore = OetScoring.OetReportedScaledScore(scaled);
            section.Grade = OetScoring.OetReportedGradeLetter(scaled);
            section.ScoreSource = "virtual_patient";
            section.ScoringVersion = "speaking-two-card-combined";
            section.ScoredAt = now;
            section.State = MockExamSectionStates.Scored;
            section.UpdatedAt = now;
            AddEvent(sitting.Id, "speaking_scored", "info", null, new { section.ScaledScore });
        }
    }

    /// <summary>Admin: give a Speaking section whose session failed for a technical reason one more start (audited).</summary>
    public async Task<object> ReopenSpeakingAsync(string sittingId, string adminId, string reason, CancellationToken ct)
    {
        var sitting = await db.MockExamSittings.FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sittingId && s.Component == MockExamComponents.Speaking, ct);
        if (section.State != MockExamSectionStates.NotCompleted || string.IsNullOrWhiteSpace(reason))
            throw ApiException.Conflict("mock_exam_reopen_not_applicable", "Only a not-completed Speaking section can be reopened, with a reason.");
        if (MockExamSittingStates.Terminal.Contains(sitting.State))
            throw ApiException.Conflict("mock_exam_reopen_closed", "The Mock is already closed.");
        var now = DateTimeOffset.UtcNow;
        section.State = MockExamSectionStates.Ready;
        section.ContentAttemptId = null;
        section.FailureReason = null;
        section.StartedAt = null;
        section.SubmittedAt = null;
        section.AssessmentDueAt = null;
        section.UpdatedAt = now;
        sitting.State = MockExamSittingStates.AwaitingSpeaking;
        sitting.UpdatedAt = now;
        AddEvent(sittingId, "speaking_reopened", "warning", adminId, new { reason });
        await db.SaveChangesAsync(ct);
        return new { reopened = true };
    }

    // ── Real Speaking Mentor: calendar ──────────────────────────────────────────────────────────────────────────

    private DateTimeOffset EarliestMentorStart(MockExamSitting sitting, MockExamSection? writing, DateTimeOffset now)
    {
        var lead = TimeSpan.FromMinutes(Tunables.MockExamsMentorLeadMinutes.Value);
        DateTimeOffset lrwEnd;
        if (sitting.LrwCompletedAt is { } done) lrwEnd = done > now ? done : now;
        else if (writing?.DeadlineAt is { } writingDeadline) lrwEnd = writingDeadline.AddSeconds(Tunables.MockExamsSubmitGraceSeconds.Value);
        else if (sitting.StartedAt is { } started) lrwEnd = started.AddMinutes(LrwMaxMinutes);
        else lrwEnd = now.AddMinutes(LrwMaxMinutes);
        var earliest = lrwEnd + lead;
        return earliest < now.AddMinutes(15) ? now.AddMinutes(15) : earliest;
    }

    /// <summary>Free mentor slots for a profession: weekly hours and extra availability minus blocked times and every booking.</summary>
    public async Task<List<MockExamMentorSlot>> MentorSlotsAsync(string profession, DateTimeOffset fromUtc, DateTimeOffset toUtc, string? onlyMentorId, string? ignoreBookingId, CancellationToken ct)
    {
        var minutes = Tunables.MockExamsMentorSessionMinutes.Value;
        var mentors = (await db.MockExamMentors.AsNoTracking().Where(m => m.IsActive).ToListAsync(ct))
            .Where(m => onlyMentorId is null || m.Id == onlyMentorId)
            .Where(m => string.IsNullOrWhiteSpace(m.ProfessionsCsv)
                || m.ProfessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(profession, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var slots = new List<MockExamMentorSlot>();
        foreach (var mentor in mentors)
        {
            var profile = await db.PrivateSpeakingTutorProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == mentor.TutorProfileId, ct);
            // The mentor's own active flag decides; a Centre-only mentor keeps an inactive private-speaking profile so
            // they are not listed for private sessions.
            if (profile is null) continue;
            TimeZoneInfo tz;
            try { tz = TimeZoneInfo.FindSystemTimeZoneById(profile.Timezone); }
            catch (Exception) { tz = TimeZoneInfo.Utc; }

            var rules = await db.PrivateSpeakingAvailabilityRules.AsNoTracking().Where(r => r.TutorProfileId == profile.Id && r.IsActive).ToListAsync(ct);
            var fromLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fromUtc, tz).DateTime);
            var toLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(toUtc, tz).DateTime);
            var overrides = await db.PrivateSpeakingAvailabilityOverrides.AsNoTracking()
                .Where(o => o.TutorProfileId == profile.Id && o.Date >= fromLocal && o.Date <= toLocal).ToListAsync(ct);
            var privateBusy = await db.PrivateSpeakingBookings.AsNoTracking()
                .Where(b => b.TutorProfileId == profile.Id && BusyPrivateStatuses.Contains(b.Status)
                    && b.SessionStartUtc < toUtc.AddHours(2) && b.SessionStartUtc > fromUtc.AddHours(-4))
                .Select(b => new { b.SessionStartUtc, b.DurationMinutes })
                .ToListAsync(ct);
            var mecBusy = await db.MockExamBookings.AsNoTracking()
                .Where(b => b.TutorProfileId == profile.Id && b.Status == MockExamBookingStatuses.Confirmed
                    && (ignoreBookingId == null || b.Id != ignoreBookingId)
                    && b.StartUtc < toUtc.AddHours(2) && b.EndUtc > fromUtc.AddHours(-2))
                .Select(b => new { b.StartUtc, b.EndUtc })
                .ToListAsync(ct);
            var busy = privateBusy.Select(b => (Start: b.SessionStartUtc, End: b.SessionStartUtc.AddMinutes(b.DurationMinutes)))
                .Concat(mecBusy.Select(b => (Start: b.StartUtc, End: b.EndUtc)))
                .ToList();

            for (var date = fromLocal; date <= toLocal; date = date.AddDays(1))
            {
                var dayOverrides = overrides.Where(o => o.Date == date).ToList();
                if (dayOverrides.Any(o => o.OverrideType == PrivateSpeakingOverrideType.Blocked && string.IsNullOrWhiteSpace(o.StartTime))) continue;

                var windows = rules
                    .Where(r => r.DayOfWeek == (int)date.DayOfWeek
                        && (r.EffectiveFrom == null || r.EffectiveFrom <= date)
                        && (r.EffectiveTo == null || r.EffectiveTo >= date))
                    .Select(r => (Start: r.StartTime, End: r.EndTime))
                    .Concat(dayOverrides.Where(o => o.OverrideType == PrivateSpeakingOverrideType.ExtraAvailability && o.StartTime != null && o.EndTime != null)
                        .Select(o => (Start: o.StartTime!, End: o.EndTime!)))
                    .ToList();
                var blocked = dayOverrides.Where(o => o.OverrideType == PrivateSpeakingOverrideType.Blocked && o.StartTime != null && o.EndTime != null)
                    .Select(o => (Start: ToUtc(date, o.StartTime!, tz), End: ToUtc(date, o.EndTime!, tz)))
                    .ToList();

                foreach (var window in windows)
                {
                    if (!TimeOnly.TryParse(window.Start, out var ws) || !TimeOnly.TryParse(window.End, out var we) || we <= ws) continue;
                    for (var t = ws; t.AddMinutes(minutes) <= we && t.AddMinutes(minutes) > t; t = t.AddMinutes(minutes))
                    {
                        var start = ToUtc(date, t.ToString("HH:mm"), tz);
                        var end = start.AddMinutes(minutes);
                        if (start < fromUtc || end > toUtc) continue;
                        if (blocked.Any(b => b.Start < end && b.End > start)) continue;
                        if (busy.Any(b => b.Start < end && b.End > start)) continue;
                        if (slots.Any(s => s.MentorId == mentor.Id && s.StartUtc == start)) continue;
                        slots.Add(new MockExamMentorSlot(mentor.Id, mentor.DisplayName, start, end));
                    }
                }
            }
        }
        return slots.OrderBy(s => s.StartUtc).ThenBy(s => s.MentorName).ToList();
    }

    private static DateTimeOffset ToUtc(DateOnly date, string hhmm, TimeZoneInfo tz)
    {
        var time = TimeOnly.TryParse(hhmm, out var parsed) ? parsed : TimeOnly.MinValue;
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, tz), TimeSpan.Zero);
    }

    public async Task<object> CandidateSlotsAsync(string userId, string sittingId, CancellationToken ct)
        => await SlotsForSittingAsync(await OwnedSittingAsync(userId, sittingId, ct), ct);

    public async Task<object> AdminSlotsAsync(string sittingId, CancellationToken ct)
        => await SlotsForSittingAsync(await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found."), ct);

    private async Task<object> SlotsForSittingAsync(MockExamSitting sitting, CancellationToken ct)
    {
        if (sitting.SpeakingRoute != MockExamRoutes.SpeakingMentor)
            throw ApiException.Conflict("mock_exam_speaking_route", "This Mock uses the Live Virtual Patient.");
        var writing = await db.MockExamSections.AsNoTracking().FirstOrDefaultAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Writing, ct);
        var now = DateTimeOffset.UtcNow;
        var from = EarliestMentorStart(sitting, writing, now);
        var to = now.AddDays(Tunables.MockExamsBookingHorizonDays.Value);
        var current = await db.MockExamBookings.AsNoTracking()
            .FirstOrDefaultAsync(b => b.SittingId == sitting.Id && b.Status == MockExamBookingStatuses.Confirmed, ct);
        var slots = from >= to ? [] : await MentorSlotsAsync(sitting.Profession, from, to, null, current?.Id, ct);
        return new
        {
            earliestUtc = from,
            timezone = sitting.CandidateTimezone,
            sessionMinutes = Tunables.MockExamsMentorSessionMinutes.Value,
            slots = slots.Select(s => new { mentorId = s.MentorId, mentor = s.MentorName, startUtc = s.StartUtc, endUtc = s.EndUtc }),
            policy = PolicyView(),
            currentBookingId = current?.Id,
        };
    }

    // ── Real Speaking Mentor: booking, reschedule, forfeit ──────────────────────────────────────────────────────

    private static void RequirePolicyAccepted(bool accepted, string? version)
    {
        if (!accepted || !string.Equals(version?.Trim(), Tunables.MockExamsPolicyVersion.Value, StringComparison.Ordinal))
        {
            throw ApiException.Validation("mock_exam_policy_not_accepted",
                "Please read and accept the Speaking appointment rescheduling and forfeiture policy first.");
        }
    }

    public async Task<object> BookMentorAsync(string userId, string sittingId, MockExamBookRequest request, CancellationToken ct)
    {
        RequirePolicyAccepted(request.AcceptPolicy, request.PolicyVersion);
        if (string.IsNullOrWhiteSpace(request.MentorId)) throw ApiException.Validation("mock_exam_mentor_required", "Choose a time slot.");
        var mentor = await db.MockExamMentors.AsNoTracking().FirstOrDefaultAsync(m => m.Id == request.MentorId && m.IsActive, ct)
            ?? throw ApiException.NotFound("mock_exam_mentor_not_found", "That mentor is not available.");

        await using var tx = await MockExamLedger.BeginUserLockAsync(db, userId, ct);
        await MockExamLedger.AcquireAdditionalLockAsync(db, "mentor:" + mentor.TutorProfileId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        var speaking = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Speaking, ct);
        if (sitting.SpeakingRoute != MockExamRoutes.SpeakingMentor || !MockExamSittingStates.Active.Contains(sitting.State) || Resolved(speaking) || speaking.State == MockExamSectionStates.Assessing)
            throw ApiException.Conflict("mock_exam_booking_not_open", "A Speaking appointment cannot be booked for this Mock.");
        if (await db.MockExamBookings.AnyAsync(b => b.SittingId == sitting.Id && b.Status == MockExamBookingStatuses.Confirmed, ct))
            throw ApiException.Conflict("mock_exam_booking_exists", "You already have an appointment. Use Reschedule to change it.");

        var now = DateTimeOffset.UtcNow;
        var slot = await ValidateSlotAsync(sitting, mentor.Id, request.StartUtc, null, now, ct);
        var timezone = NormalizeTimezone(request.Timezone) ?? sitting.CandidateTimezone ?? "UTC";
        var booking = new MockExamBooking
        {
            Id = NewId("meb_"),
            SittingId = sitting.Id,
            UserId = userId,
            MentorId = mentor.Id,
            MentorUserId = mentor.ExpertUserId,
            TutorProfileId = mentor.TutorProfileId,
            StartUtc = slot.StartUtc,
            EndUtc = slot.EndUtc,
            CandidateTimezone = timezone,
            Status = MockExamBookingStatuses.Confirmed,
            PolicyVersion = Tunables.MockExamsPolicyVersion.Value,
            PolicyAcceptedAt = now,
            ZoomStatus = Tunables.MockExamsZoomEnabled.Value ? "pending" : "disabled",
            RemindersSent = string.Empty,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.MockExamBookings.Add(booking);
        sitting.CandidateTimezone = timezone;
        sitting.UpdatedAt = now;
        AddEvent(sitting.Id, "speaking_booked", "info", userId, new
        {
            booking.Id, mentor = mentor.Id, booking.StartUtc, policyVersion = booking.PolicyVersion, policyAcceptedAt = now, accepted = true,
        });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = now, ActorId = userId, ActorName = "learner",
            Action = "Mock Exam Speaking Policy Accepted", ResourceType = "MockExamBooking", ResourceId = booking.Id,
            Details = $"policy {booking.PolicyVersion} accepted at {now:O} for sitting {sitting.Reference}",
        });
        await QueueBookingNoticesAsync(sitting, booking, "booking_confirmed", ct);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return await SittingViewAsync(sitting, true, ct);
    }

    private async Task<MockExamMentorSlot> ValidateSlotAsync(MockExamSitting sitting, string mentorId, DateTimeOffset startUtc, string? ignoreBookingId, DateTimeOffset now, CancellationToken ct)
    {
        var writing = await db.MockExamSections.AsNoTracking().FirstOrDefaultAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Writing, ct);
        var earliest = EarliestMentorStart(sitting, writing, now);
        var start = startUtc.ToUniversalTime();
        if (start < earliest)
            throw ApiException.Conflict("mock_exam_slot_too_early", "That time is too soon: the Speaking appointment must come after Listening, Reading and Writing.");
        var slots = await MentorSlotsAsync(sitting.Profession, start.AddMinutes(-1), start.AddMinutes(Tunables.MockExamsMentorSessionMinutes.Value + 1), mentorId, ignoreBookingId, ct);
        return slots.FirstOrDefault(s => s.StartUtc == start)
            ?? throw ApiException.Conflict("mock_exam_slot_taken", "That time slot is no longer available. Please choose another.");
    }

    public async Task<object> RescheduleAsync(string actorId, string? userIdOrNullForAdmin, string sittingId, MockExamBookRequest request, bool platformResponsible, CancellationToken ct)
    {
        var sittingRow = await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        if (userIdOrNullForAdmin is not null && sittingRow.UserId != userIdOrNullForAdmin)
            throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        if (!platformResponsible) RequirePolicyAccepted(request.AcceptPolicy, request.PolicyVersion);

        var current = await db.MockExamBookings.AsNoTracking()
            .Where(b => b.SittingId == sittingId && (b.Status == MockExamBookingStatuses.Confirmed
                || (platformResponsible && (b.Status == MockExamBookingStatuses.Incomplete || b.Status == MockExamBookingStatuses.NoShow || b.Status == MockExamBookingStatuses.CancelledPlatform))))
            .OrderByDescending(b => b.CreatedAt)
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.Conflict("mock_exam_no_booking", "There is no appointment to reschedule.");
        var mentorId = string.IsNullOrWhiteSpace(request.MentorId) ? current.MentorId : request.MentorId;
        var mentor = await db.MockExamMentors.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mentorId && m.IsActive, ct)
            ?? throw ApiException.NotFound("mock_exam_mentor_not_found", "That mentor is not available.");

        await using var tx = await MockExamLedger.BeginUserLockAsync(db, sittingRow.UserId, ct);
        await MockExamLedger.AcquireAdditionalLockAsync(db, "mentor:" + mentor.TutorProfileId, ct);
        var sitting = await db.MockExamSittings.FirstAsync(s => s.Id == sittingId, ct);
        var booking = await db.MockExamBookings.FirstAsync(b => b.Id == current.Id, ct);
        var speaking = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Speaking, ct);
        if (!MockExamSittingStates.Active.Contains(sitting.State) || speaking.State is MockExamSectionStates.Scored or MockExamSectionStates.Forfeited or MockExamSectionStates.Assessing)
            throw ApiException.Conflict("mock_exam_booking_not_open", "This appointment can no longer be changed.");

        var now = DateTimeOffset.UtcNow;
        if (!platformResponsible)
        {
            if (booking.Status != MockExamBookingStatuses.Confirmed)
                throw ApiException.Conflict("mock_exam_no_booking", "There is no appointment to reschedule.");
            if (booking.RescheduleCount >= Tunables.MockExamsRescheduleLimit.Value)
                throw ApiException.Conflict("mock_exam_reschedule_limit", "You have used all reschedules allowed for this appointment.");
            if (booking.StartUtc - now < TimeSpan.FromHours(Tunables.MockExamsRescheduleMinNoticeHours.Value))
                throw ApiException.Conflict("mock_exam_reschedule_too_late",
                    $"Appointments can be rescheduled up to {Tunables.MockExamsRescheduleMinNoticeHours.Value} hours before the start.");
        }

        var slot = await ValidateSlotAsync(sitting, mentor.Id, request.StartUtc, booking.Id, now, ct);
        var oldStart = booking.StartUtc;
        var oldMeeting = booking.ZoomMeetingId;
        var oldMentorUserId = booking.MentorUserId;
        booking.MentorId = mentor.Id;
        booking.MentorUserId = mentor.ExpertUserId;
        booking.TutorProfileId = mentor.TutorProfileId;
        booking.StartUtc = slot.StartUtc;
        booking.EndUtc = slot.EndUtc;
        booking.Status = MockExamBookingStatuses.Confirmed;
        if (!platformResponsible)
        {
            booking.RescheduleCount++;
            booking.PolicyVersion = Tunables.MockExamsPolicyVersion.Value;
            booking.PolicyAcceptedAt = now;
        }
        booking.ZoomMeetingId = null;
        booking.ZoomJoinUrl = null;
        booking.ZoomStartUrl = null;
        booking.ZoomPassword = null;
        booking.ZoomError = null;
        booking.ZoomAttempts = 0;
        booking.ZoomStatus = Tunables.MockExamsZoomEnabled.Value ? "pending" : "disabled";
        booking.RemindersSent = string.Empty;
        booking.CompletionConfirmedAt = null;
        booking.CompletionConfirmedBy = null;
        booking.UpdatedAt = now;
        if (speaking.State == MockExamSectionStates.NotCompleted && platformResponsible)
        {
            speaking.State = sitting.LrwCompletedAt is null ? MockExamSectionStates.Locked : MockExamSectionStates.Ready;
            speaking.FailureReason = null;
            speaking.UpdatedAt = now;
        }
        AddEvent(sitting.Id, platformResponsible ? "speaking_rebooked_free" : "speaking_rescheduled", "info", actorId,
            new { booking.Id, from = oldStart, to = booking.StartUtc, booking.RescheduleCount, policyVersion = booking.PolicyVersion });
        await QueueBookingNoticesAsync(sitting, booking, "booking_rescheduled", ct, oldMentorUserId != booking.MentorUserId ? oldMentorUserId : null);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        await TryDeleteZoomAsync(oldMeeting, ct);
        return await SittingViewAsync(sitting, userIdOrNullForAdmin is not null, ct);
    }

    public async Task<object> ForfeitSpeakingAsync(string userId, string sittingId, MockExamForfeitRequest request, CancellationToken ct)
    {
        RequirePolicyAccepted(request.AcceptWarning, request.PolicyVersion);
        if (!string.Equals(request.Confirm?.Trim(), "FORFEIT", StringComparison.Ordinal))
            throw ApiException.Validation("mock_exam_forfeit_confirm", "Type FORFEIT to confirm that you give up your Speaking appointment.");

        await using var tx = await MockExamLedger.BeginUserLockAsync(db, userId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        var speaking = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Speaking, ct);
        if (sitting.SpeakingRoute != MockExamRoutes.SpeakingMentor || !MockExamSittingStates.Active.Contains(sitting.State) || Resolved(speaking) || speaking.State == MockExamSectionStates.Assessing)
            throw ApiException.Conflict("mock_exam_forfeit_not_open", "Speaking cannot be forfeited for this Mock.");

        var now = DateTimeOffset.UtcNow;
        var booking = await db.MockExamBookings.FirstOrDefaultAsync(b => b.SittingId == sitting.Id && b.Status == MockExamBookingStatuses.Confirmed, ct);
        var meeting = booking?.ZoomMeetingId;
        if (booking is not null)
        {
            booking.Status = MockExamBookingStatuses.Forfeited;
            booking.ForfeitedAt = now;
            booking.UpdatedAt = now;
            await QueueBookingNoticesAsync(sitting, booking, "booking_forfeited", ct);
        }
        speaking.State = MockExamSectionStates.Forfeited;
        speaking.FailureReason = "Not Completed / Forfeited";
        speaking.UpdatedAt = now;
        await MockExamLedger.ForfeitAsync(db, sitting.Id, MockExamEntitlementKinds.SpeakingMentor, "voluntary forfeit", now, ct);
        AddEvent(sitting.Id, "speaking_forfeited", "warning", userId, new { policyVersion = Tunables.MockExamsPolicyVersion.Value, acceptedAt = now, confirmed = true });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = now, ActorId = userId, ActorName = "learner",
            Action = "Mock Exam Speaking Forfeited", ResourceType = "MockExamSitting", ResourceId = sitting.Id,
            Details = $"{sitting.Reference}: forfeit confirmed under policy {Tunables.MockExamsPolicyVersion.Value}",
        });
        // Forfeiting before the written exam keeps Listening, Reading and Writing available (section 09).
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        await TryDeleteZoomAsync(meeting, ct);
        await SyncSittingAsync(sitting.Id, ct);
        return await SittingViewAsync(sitting, true, ct);
    }

    private async Task TryDeleteZoomAsync(string? meetingId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(meetingId) || !long.TryParse(meetingId, out var id)) return;
        try { await zoom.DeleteMeetingAsync(id, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Mock Exam Centre could not delete Zoom meeting {MeetingId}.", meetingId);
        }
    }

    // ── Mentor actions ──────────────────────────────────────────────────────────────────────────────────────────

    private async Task<(MockExamBooking Booking, MockExamSitting Sitting)> MentorBookingAsync(string expertUserId, string bookingId, bool isAdmin, CancellationToken ct)
    {
        var booking = await db.MockExamBookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct)
            ?? throw ApiException.NotFound("mock_exam_booking_not_found", "Appointment not found.");
        if (!isAdmin && booking.MentorUserId != expertUserId)
            throw ApiException.NotFound("mock_exam_booking_not_found", "Appointment not found.");
        var sitting = await db.MockExamSittings.FirstAsync(s => s.Id == booking.SittingId, ct);
        return (booking, sitting);
    }

    public async Task<object> MentorBookingsAsync(string expertUserId, CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-14);
        var bookings = await db.MockExamBookings.AsNoTracking()
            .Where(b => b.MentorUserId == expertUserId && b.StartUtc > since)
            .OrderBy(b => b.StartUtc)
            .ToListAsync(ct);
        var sittingIds = bookings.Select(b => b.SittingId).ToList();
        var sittings = await db.MockExamSittings.AsNoTracking().Where(s => sittingIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var userIds = bookings.Select(b => b.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var assessments = await db.MockExamAssessments.AsNoTracking()
            .Where(a => sittingIds.Contains(a.SittingId) && a.Component == MockExamComponents.Speaking)
            .ToDictionaryAsync(a => a.SittingId, ct);
        var now = DateTimeOffset.UtcNow;
        return new
        {
            serverNow = now,
            bookings = bookings.Select(b => new
            {
                id = b.Id,
                reference = sittings.TryGetValue(b.SittingId, out var s) ? s.Reference : null,
                profession = s?.Profession,
                candidate = names.TryGetValue(b.UserId, out var n) ? n : "Candidate",
                startUtc = b.StartUtc,
                endUtc = b.EndUtc,
                status = b.Status,
                hostUrl = b.Status == MockExamBookingStatuses.Confirmed && now >= b.StartUtc.AddMinutes(-30) && now <= b.EndUtc.AddMinutes(30) ? b.ZoomStartUrl : null,
                meetingReady = !string.IsNullOrWhiteSpace(b.ZoomStartUrl),
                zoomStatus = b.ZoomStatus,
                completionConfirmedAt = b.CompletionConfirmedAt,
                assessmentId = assessments.TryGetValue(b.SittingId, out var a) ? a.Id : null,
                assessmentState = a?.State,
                assessmentDueAt = a?.DueAt,
            }),
        };
    }

    /// <summary>
    /// The role-player material of one appointment: only the assigned mentor (or an admin), only from 30 minutes before
    /// the start until the assessment is published (brief section 07).
    /// </summary>
    public async Task<object> MentorMaterialsAsync(string expertUserId, string bookingId, bool isAdmin, CancellationToken ct)
    {
        var (booking, sitting) = await MentorBookingAsync(expertUserId, bookingId, isAdmin, ct);
        var now = DateTimeOffset.UtcNow;
        var published = await db.MockExamAssessments.AsNoTracking()
            .AnyAsync(a => a.SittingId == sitting.Id && a.Component == MockExamComponents.Speaking && a.State == MockExamAssessmentStates.Published, ct);
        if (!isAdmin && (now < booking.StartUtc.AddMinutes(-30) || published))
            throw ApiException.Forbidden("mock_exam_materials_closed", "The role-play material opens 30 minutes before the appointment.");
        return new { reference = sitting.Reference, profession = sitting.Profession, cards = await SpeakingCardsAsync(sitting, includeRolePlayer: true, ct) };
    }

    private async Task<List<object>> SpeakingCardsAsync(MockExamSitting sitting, bool includeRolePlayer, CancellationToken ct)
    {
        var cards = new List<object>();
        var set = await db.SpeakingMockSets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sitting.SpeakingMockSetId, ct);
        if (set is null) return cards;
        var number = 1;
        foreach (var contentId in new[] { set.RolePlay1ContentId, set.RolePlay2ContentId })
        {
            var card = await db.RolePlayCards.AsNoTracking().FirstOrDefaultAsync(c => c.ContentItemId == contentId, ct);
            if (card is null) continue;
            var script = includeRolePlayer
                ? await db.InterlocutorScripts.AsNoTracking().FirstOrDefaultAsync(s => s.RolePlayCardId == card.Id, ct)
                : null;
            cards.Add(new
            {
                number = number++,
                title = card.ScenarioTitle,
                setting = card.Setting,
                candidateRole = card.CandidateRole,
                interlocutorRole = card.InterlocutorRole,
                patientName = card.PatientName,
                patientAge = card.PatientAge,
                background = card.Background,
                tasks = card.Tasks,
                prepSeconds = card.PrepTimeSeconds,
                rolePlaySeconds = card.RolePlayTimeSeconds,
                rolePlayer = script is null ? null : new
                {
                    background = script.PatientBackground,
                    tasks = script.PatientTasks,
                    opening = script.OpeningResponse,
                },
            });
        }
        return cards;
    }

    /// <summary>
    /// Mentor confirms the session took place: Speaking becomes a pending assessment due one hour after the appointment
    /// ENDS (owner addendum v1.2), not one hour after the click, so a late confirmation can never stretch the promise.
    /// </summary>
    public async Task<object> MentorConfirmCompletedAsync(string expertUserId, string bookingId, bool isAdmin, CancellationToken ct)
    {
        var (booking, sitting) = await MentorBookingAsync(expertUserId, bookingId, isAdmin, ct);
        var now = DateTimeOffset.UtcNow;
        if (booking.Status != MockExamBookingStatuses.Confirmed)
            throw ApiException.Conflict("mock_exam_booking_state", "This appointment is not open.");
        if (now < booking.StartUtc.AddMinutes(10))
            throw ApiException.Conflict("mock_exam_booking_not_started", "You can confirm completion once the session has taken place.");
        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Speaking, ct);
        if (sitting.LrwCompletedAt is null)
            throw ApiException.Conflict("mock_exam_lrw_not_done", "The candidate has not finished Listening, Reading and Writing; contact an admin.");

        var due = booking.EndUtc.AddMinutes(Tunables.MockExamsMentorSpeakingSlaMinutes.Value);
        booking.Status = MockExamBookingStatuses.Completed;
        booking.CompletionConfirmedAt = now;
        booking.CompletionConfirmedBy = expertUserId;
        booking.UpdatedAt = now;
        section.State = MockExamSectionStates.Assessing;
        section.StartedAt ??= booking.StartUtc;
        section.SubmittedAt = now;
        section.AssessmentDueAt = due;
        section.UpdatedAt = now;
        sitting.SpeakingCompletedAt = now;
        sitting.UpdatedAt = now;
        if (!await db.MockExamAssessments.AnyAsync(a => a.SectionId == section.Id, ct))
        {
            db.MockExamAssessments.Add(new MockExamAssessment
            {
                Id = NewId("mea_"),
                SittingId = sitting.Id,
                SectionId = section.Id,
                CandidateUserId = sitting.UserId,
                Component = MockExamComponents.Speaking,
                Route = MockExamRoutes.SpeakingMentor,
                State = MockExamAssessmentStates.Pending,
                AssessorUserId = booking.MentorUserId,
                SubmittedAt = now,
                DueAt = due,
                CriterionScoresJson = "{}",
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        AddEvent(sitting.Id, "speaking_completion_confirmed", "info", expertUserId, new { booking.Id, due });
        await db.SaveChangesAsync(ct);
        return new { confirmed = true, assessmentDueAt = due };
    }

    /// <summary>No-show or an incomplete session: never graded automatically; the configured policy or an admin decides.</summary>
    public async Task<object> MentorReportProblemAsync(string expertUserId, string bookingId, string kind, string? note, bool isAdmin, CancellationToken ct)
    {
        var (booking, sitting) = await MentorBookingAsync(expertUserId, bookingId, isAdmin, ct);
        var now = DateTimeOffset.UtcNow;
        if (booking.Status != MockExamBookingStatuses.Confirmed)
            throw ApiException.Conflict("mock_exam_booking_state", "This appointment is not open.");
        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Speaking, ct);

        if (kind == "no_show")
        {
            if (now < booking.StartUtc.AddMinutes(Tunables.MockExamsNoShowGraceMinutes.Value))
                throw ApiException.Conflict("mock_exam_no_show_too_early", $"A no-show can be recorded {Tunables.MockExamsNoShowGraceMinutes.Value} minutes after the start.");
            booking.Status = MockExamBookingStatuses.NoShow;
            if (Tunables.MockExamsNoShowPolicy.Value == "forfeit")
            {
                section.State = MockExamSectionStates.NotCompleted;
                section.FailureReason = "Not Completed - the candidate did not attend the Speaking appointment.";
                await MockExamLedger.ForfeitAsync(db, sitting.Id, MockExamEntitlementKinds.SpeakingMentor, "candidate no-show", now, ct);
            }
            else
            {
                section.FailureReason = "Appointment missed - waiting for an admin decision.";
            }
        }
        else if (kind == "incomplete")
        {
            booking.Status = MockExamBookingStatuses.Incomplete;
            section.FailureReason = "The Speaking session could not be completed - waiting for an admin decision.";
        }
        else
        {
            throw ApiException.Validation("mock_exam_problem_kind", "Choose no_show or incomplete.");
        }

        booking.UpdatedAt = now;
        section.UpdatedAt = now;
        AddEvent(sitting.Id, "speaking_" + kind, "error", expertUserId, new { booking.Id, note });
        await db.SaveChangesAsync(ct);
        return new { recorded = kind, policy = Tunables.MockExamsNoShowPolicy.Value };
    }

    /// <summary>Admin decision after a no-show/incomplete session: close Speaking as Not Completed (rebooking uses Reschedule).</summary>
    public async Task<object> AdminCloseSpeakingAsync(string sittingId, string adminId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw ApiException.Validation("mock_exam_reason_required", "Give a reason.");
        var sitting = await db.MockExamSittings.FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sittingId && s.Component == MockExamComponents.Speaking, ct);
        if (Resolved(section) || section.State == MockExamSectionStates.Assessing)
            throw ApiException.Conflict("mock_exam_close_not_applicable", "Speaking is already finished or being assessed.");
        var now = DateTimeOffset.UtcNow;
        section.State = MockExamSectionStates.NotCompleted;
        section.FailureReason = "Not Completed";
        section.UpdatedAt = now;
        var booking = await db.MockExamBookings.FirstOrDefaultAsync(b => b.SittingId == sittingId && b.Status == MockExamBookingStatuses.Confirmed, ct);
        if (booking is not null)
        {
            booking.Status = MockExamBookingStatuses.CancelledPlatform;
            booking.UpdatedAt = now;
        }
        if (sitting.SpeakingRoute == MockExamRoutes.SpeakingMentor)
        {
            await MockExamLedger.ForfeitAsync(db, sittingId, MockExamEntitlementKinds.SpeakingMentor, "closed by admin: " + reason, now, ct);
        }
        AddEvent(sittingId, "speaking_closed_by_admin", "warning", adminId, new { reason });
        await db.SaveChangesAsync(ct);
        await SyncSittingAsync(sittingId, ct);
        return new { closed = true };
    }

    /// <summary>
    /// Staff test fixture (owner brief of 10 Dec 2026: "use approved fixtures ... no fresh Speaking QA"). Completes a RUNNING Live
    /// Virtual Patient session of a staff TEST sitting with a stated combined score, so the Standard + Virtual and Personal + Virtual
    /// routes can be taken to their full four-score result without a live voice session. It writes only what a finished session
    /// writes (state, completion time, combined scaled snapshot) and then runs the normal sitting sync, so the score release, the
    /// result record, the PDF, the e-mail and the dashboard are the real ones. Refused for a real learner's sitting (the set must be
    /// a MEC-TEST set), refused while the Centre is public, refused unless the virtual session has started, audited with the reason
    /// and the figure. It calls no provider and bills nothing.
    /// </summary>
    public async Task<object> AdminApplyVirtualSpeakingFixtureAsync(string sittingId, string adminId, int? combinedScaled, string reason, CancellationToken ct)
    {
        if (MockExamRelease.Mode == MockExamRelease.Public)
            throw ApiException.Conflict("mock_exam_fixture_public", "Test fixtures are available only while the Centre is not public.");
        if (string.IsNullOrWhiteSpace(reason)) throw ApiException.Validation("mock_exam_reason_required", "Give a reason.");
        if (combinedScaled is not { } figure || figure < 0 || figure > 500 || figure % 10 != 0)
            throw ApiException.Validation("mock_exam_fixture_score", "The combined score must be 0 to 500 in steps of 10.");

        var sitting = await db.MockExamSittings.FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        if (!sitting.SetCode.StartsWith("MEC-TEST-", StringComparison.OrdinalIgnoreCase))
            throw ApiException.Conflict("mock_exam_fixture_test_set_only", "A fixture can be applied only to a sitting of a staff test set.");
        if (sitting.SpeakingRoute != MockExamRoutes.SpeakingVirtual)
            throw ApiException.Conflict("mock_exam_speaking_route", "This Mock uses a Real Speaking Mentor appointment.");
        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sittingId && s.Component == MockExamComponents.Speaking, ct);
        if (section.State != MockExamSectionStates.InProgress || string.IsNullOrWhiteSpace(section.ContentAttemptId))
            throw ApiException.Conflict("mock_exam_fixture_not_running", "The virtual Speaking session must have started and not finished.");
        var exam = await db.SpeakingExamSessions.FirstOrDefaultAsync(e => e.Id == section.ContentAttemptId && e.UserId == sitting.UserId, ct)
            ?? throw ApiException.NotFound("mock_exam_fixture_exam_missing", "The virtual Speaking session was not found.");
        if (exam.State is SpeakingExamState.Completed or SpeakingExamState.Cancelled or SpeakingExamState.Expired)
            throw ApiException.Conflict("mock_exam_fixture_not_running", "The virtual Speaking session is already finished.");

        var now = DateTimeOffset.UtcNow;
        exam.State = SpeakingExamState.Completed;
        exam.CompletedAt = now;
        exam.CombinedScaledSnapshot = figure;
        exam.UpdatedAt = now;
        AddEvent(sittingId, "speaking_virtual_fixture", "warning", adminId, new { reason, combinedScaled = figure, fixture = true });
        await db.SaveChangesAsync(ct);
        await SyncSittingAsync(sittingId, ct);
        return new { applied = true, fixture = true, combinedScaled = figure };
    }
}

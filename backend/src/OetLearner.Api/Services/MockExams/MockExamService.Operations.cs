using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// Background operations of the Centre (run by <see cref="MockExamWorker"/>): the e-mail outbox (claimed, retried,
/// never regenerated), Zoom provisioning, appointment reminders, new-assessment notices, overdue escalation, and the
/// closing of Speaking that was never taken before the entitlement expired.
/// </summary>
public sealed partial class MockExamService
{
    private const int ZoomMaxAttempts = 6;

    // ── Outbox ──────────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<bool> QueueMessageAsync(string? sittingId, string? bookingId, string kind, string dedupeKey, string? recipientUserId,
        string? email, string subject, string body, object? extra, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) return false;
        var key = MockExamLedger.Fit(dedupeKey, 200)!;
        if (db.MockExamMessages.Local.Any(m => m.DedupeKey == key) || await db.MockExamMessages.AnyAsync(m => m.DedupeKey == key, ct)) return false;
        var now = DateTimeOffset.UtcNow;
        var payload = new Dictionary<string, object?> { ["body"] = body };
        if (extra is not null)
        {
            foreach (var p in JsonSerializer.SerializeToElement(extra, JsonSupport.Options).EnumerateObject()) payload[p.Name] = p.Value;
        }
        db.MockExamMessages.Add(new MockExamMessage
        {
            Id = NewId("mem_"),
            SittingId = sittingId,
            BookingId = bookingId,
            Kind = MockExamLedger.Fit(kind, 48)!,
            DedupeKey = key,
            RecipientUserId = recipientUserId,
            ToEmail = email.Trim(),
            Subject = MockExamLedger.Fit(subject, 300)!,
            PayloadJson = JsonSerializer.Serialize(payload, JsonSupport.Options),
            Status = MockExamMessageStatuses.Queued,
            NextAttemptAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
        return true;
    }

    private static string FormatLocal(DateTimeOffset utc, string? timezone)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timezone) ? "UTC" : timezone); }
        catch (Exception) { tz = TimeZoneInfo.Utc; }
        var local = TimeZoneInfo.ConvertTime(utc, tz);
        return local.ToString("dddd d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture) + $" ({tz.Id})";
    }

    private async Task QueueBookingNoticesAsync(MockExamSitting sitting, MockExamBooking booking, string kind, CancellationToken ct, string? previousMentorUserId = null)
    {
        var candidate = await db.Users.AsNoTracking().Where(u => u.Id == booking.UserId).Select(u => new { u.Email, u.DisplayName }).FirstOrDefaultAsync(ct);
        var mentor = await db.ExpertUsers.AsNoTracking().Where(e => e.Id == booking.MentorUserId).Select(e => new { e.Email, e.DisplayName, e.Timezone }).FirstOrDefaultAsync(ct);
        var ticks = booking.StartUtc.UtcTicks;
        var candidateTime = FormatLocal(booking.StartUtc, booking.CandidateTimezone);
        var mentorTime = FormatLocal(booking.StartUtc, mentor?.Timezone);
        var dashboard = AppLink($"/mock-exams/sittings/{sitting.Id}");
        var mentorPortal = AppLink("/expert/mock-exams");

        (string Subject, string Body) forCandidate, forMentor;
        switch (kind)
        {
            case "booking_confirmed":
                forCandidate = ("Your Speaking Mock appointment is booked",
                    $"Your Real Speaking Mentor appointment for Mock {sitting.Reference} is booked for {candidateTime}.\n\n"
                    + $"Join from your Mock dashboard with the Join Speaking Exam button, which opens 15 minutes before the start: {dashboard}\n\n"
                    + $"Rescheduling: up to {Tunables.MockExamsRescheduleLimit.Value} time(s), at least {Tunables.MockExamsRescheduleMinNoticeHours.Value} hours before the start.\n\n"
                    + SpeakingPolicyWarning);
                forMentor = ("New Speaking Mock appointment",
                    $"A Speaking Mock appointment ({sitting.Reference}, {sitting.Profession}) is booked with you for {mentorTime}.\n\nOpen your Mock appointments: {mentorPortal}");
                break;
            case "booking_rescheduled":
                forCandidate = ("Your Speaking Mock appointment has moved",
                    $"Your Speaking Mock appointment for Mock {sitting.Reference} is now on {candidateTime}.\n\nYour Mock dashboard: {dashboard}");
                forMentor = ("Speaking Mock appointment (re)scheduled with you",
                    $"The Speaking Mock appointment {sitting.Reference} is now on {mentorTime}.\n\nOpen your Mock appointments: {mentorPortal}");
                break;
            case "booking_forfeited":
                forCandidate = ("Speaking Mock appointment forfeited",
                    $"You forfeited the Speaking appointment of Mock {sitting.Reference}. Speaking will show as Not Completed / Forfeited and an incomplete Mock summary will be issued with your other results.");
                forMentor = ("Speaking Mock appointment cancelled",
                    $"The candidate forfeited the Speaking Mock appointment {sitting.Reference} on {mentorTime}. No session is needed.");
                break;
            case "booking_cancelled_platform":
                forCandidate = ("Your Speaking Mock appointment was cancelled",
                    $"Your Speaking Mock appointment for Mock {sitting.Reference} was cancelled by our team. You have not lost anything: see your Mock dashboard for the next step: {dashboard}");
                forMentor = ("Speaking Mock appointment cancelled",
                    $"The Speaking Mock appointment {sitting.Reference} on {mentorTime} was cancelled by an administrator. No session is needed.");
                break;
            default:
                return;
        }

        await QueueMessageAsync(sitting.Id, booking.Id, kind, $"{kind}:{booking.Id}:{ticks}:candidate", booking.UserId, candidate?.Email,
            forCandidate.Subject, forCandidate.Body, null, ct);
        await QueueMessageAsync(sitting.Id, booking.Id, kind, $"{kind}:{booking.Id}:{ticks}:mentor:{booking.MentorUserId}", booking.MentorUserId, mentor?.Email,
            forMentor.Subject, forMentor.Body, null, ct);

        if (!string.IsNullOrWhiteSpace(previousMentorUserId))
        {
            var previous = await db.ExpertUsers.AsNoTracking().Where(e => e.Id == previousMentorUserId).Select(e => e.Email).FirstOrDefaultAsync(ct);
            await QueueMessageAsync(sitting.Id, booking.Id, "booking_moved_away", $"booking_moved_away:{booking.Id}:{ticks}:{previousMentorUserId}", previousMentorUserId, previous,
                "Speaking Mock appointment moved to another mentor",
                $"The Speaking Mock appointment {sitting.Reference} is no longer with you. No session is needed.", null, ct);
        }
    }

    /// <summary>Sends due messages. Each is claimed first, so two processes never send the same message.</summary>
    public async Task<int> DeliverMessagesAsync(IEmailSender sender, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var maxAttempts = Math.Max(1, Tunables.MockExamsEmailMaxAttempts.Value);

        // A message left "sending" by a crashed process is NOT re-sent automatically (it may have gone out): it is marked
        // failed for an admin to resend from the sitting page.
        var staleBefore = now.AddMinutes(-15);
        await db.MockExamMessages
            .Where(m => m.Status == MockExamMessageStatuses.Sending && m.ClaimedAt != null && m.ClaimedAt < staleBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.Status, MockExamMessageStatuses.Failed)
                .SetProperty(m => m.LastError, "Delivery not confirmed (process stopped while sending). Resend from the admin page if needed.")
                .SetProperty(m => m.UpdatedAt, now), ct);

        var due = await db.MockExamMessages.AsNoTracking()
            .Where(m => m.Status == MockExamMessageStatuses.Queued && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt)
            .Select(m => m.Id)
            .Take(40)
            .ToListAsync(ct);
        var sent = 0;
        foreach (var id in due)
        {
            var claimedAt = DateTimeOffset.UtcNow;
            var claimed = await db.MockExamMessages
                .Where(m => m.Id == id && m.Status == MockExamMessageStatuses.Queued)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Status, MockExamMessageStatuses.Sending)
                    .SetProperty(m => m.ClaimedAt, claimedAt)
                    .SetProperty(m => m.Attempts, m => m.Attempts + 1), ct);
            if (claimed != 1) continue;

            var message = await db.MockExamMessages.AsNoTracking().FirstAsync(m => m.Id == id, ct);
            string status;
            string? error = null;
            try
            {
                var payload = JsonSupport.Deserialize<Dictionary<string, JsonElement>>(message.PayloadJson, new());
                var body = payload.TryGetValue("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? string.Empty : string.Empty;
                List<EmailAttachment>? attachments = null;
                string? html = null;
                if (payload.TryGetValue("attachStatement", out var attach) && attach.ValueKind == JsonValueKind.True && message.SittingId is not null)
                {
                    var result = await db.MockExamResults.AsNoTracking().FirstOrDefaultAsync(r => r.SittingId == message.SittingId && r.PublishedAt != null, ct);
                    var sittingRow = await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == message.SittingId, ct);
                    if (result is not null && sittingRow is not null && sittingRow.State != MockExamSittingStates.Invalidated)
                    {
                        var name = await db.Users.AsNoTracking().Where(u => u.Id == result.UserId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct);
                        attachments = [new EmailAttachment($"mock-statement-{result.Reference}.pdf", "application/pdf", RenderStatement(result, name ?? "Candidate", sittingRow.CandidateTimezone))];
                        // The branded e-mail and its graph come from the same result row as the attached Statement PDF.
                        html = ResultEmailHtml(result, name ?? "Candidate", AppLink($"/mock-exams/results/{sittingRow.Id}"));
                    }
                }
                await sender.SendAsync(new EmailMessage(
                    To: message.ToEmail,
                    Subject: message.Subject,
                    TextBody: body,
                    HtmlBody: html,
                    Attachments: attachments,
                    Lane: EmailLane.Product,
                    Category: "mock-exam-centre",
                    EventKey: "MockExam:" + message.Kind,
                    CorrelationId: message.Id), ct);
                status = MockExamMessageStatuses.Sent;
                sent++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                status = message.Attempts >= maxAttempts ? MockExamMessageStatuses.Failed : MockExamMessageStatuses.Queued;
                error = MockExamLedger.Fit($"{ex.GetType().Name}: {ex.Message}", 1000);
                logger.LogWarning(ex, "Mock Exam Centre e-mail {MessageId} failed (attempt {Attempt}).", message.Id, message.Attempts);
            }

            var finishedAt = DateTimeOffset.UtcNow;
            var nextAttempt = finishedAt.AddMinutes(Math.Min(120, 2 * Math.Pow(2, Math.Max(0, message.Attempts - 1))));
            await db.MockExamMessages.Where(m => m.Id == id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Status, status)
                    .SetProperty(m => m.SentAt, status == MockExamMessageStatuses.Sent ? (DateTimeOffset?)finishedAt : null)
                    .SetProperty(m => m.LastError, error)
                    .SetProperty(m => m.NextAttemptAt, nextAttempt)
                    .SetProperty(m => m.UpdatedAt, finishedAt), ct);
            if (message.Kind == "result_ready" && message.SittingId is not null && status != MockExamMessageStatuses.Queued)
            {
                await db.MockExamResults.Where(r => r.SittingId == message.SittingId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(r => r.EmailStatus, status)
                        .SetProperty(r => r.EmailSentAt, status == MockExamMessageStatuses.Sent ? (DateTimeOffset?)finishedAt : null), ct);
            }
        }
        return sent;
    }

    public async Task<object> AdminResendMessageAsync(string messageId, string adminId, CancellationToken ct)
    {
        var message = await db.MockExamMessages.FirstOrDefaultAsync(m => m.Id == messageId, ct)
            ?? throw ApiException.NotFound("mock_exam_message_not_found", "Message not found.");
        if (message.Status != MockExamMessageStatuses.Failed)
            throw ApiException.Conflict("mock_exam_message_not_failed", "Only a failed message can be sent again.");
        if (message.SittingId is not null && await db.MockExamSittings.AnyAsync(s => s.Id == message.SittingId && s.State == MockExamSittingStates.Invalidated, ct))
            throw ApiException.Conflict("mock_exam_sitting_invalidated", "The Mock was invalidated.");
        var now = DateTimeOffset.UtcNow;
        message.Status = MockExamMessageStatuses.Queued;
        message.Attempts = 0;
        message.NextAttemptAt = now;
        message.LastError = null;
        message.UpdatedAt = now;
        if (message.SittingId is not null) AddEvent(message.SittingId, "message_resend", "info", adminId, new { message.Kind });
        await db.SaveChangesAsync(ct);
        return new { queued = true };
    }

    // ── Zoom ────────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<int> ProvisionZoomAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // A claim left "creating" may already have a meeting: never retried automatically, an admin decides.
        await db.MockExamBookings
            .Where(b => b.ZoomStatus == "creating" && b.UpdatedAt < now.AddMinutes(-10))
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.ZoomStatus, "failed")
                .SetProperty(b => b.ZoomError, "Meeting creation was interrupted. Retry or set the link manually.")
                .SetProperty(b => b.UpdatedAt, now), ct);

        if (!Tunables.MockExamsZoomEnabled.Value) return 0;
        var pending = await db.MockExamBookings.AsNoTracking()
            .Where(b => b.Status == MockExamBookingStatuses.Confirmed && b.ZoomStatus == "pending" && b.EndUtc > now)
            .OrderBy(b => b.StartUtc).Select(b => b.Id).Take(20).ToListAsync(ct);
        if (pending.Count == 0) return 0;
        if (!await zoom.IsEnabledAsync(ct))
        {
            await db.MockExamBookings.Where(b => pending.Contains(b.Id))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(b => b.ZoomStatus, "failed")
                    .SetProperty(b => b.ZoomError, "Zoom is switched off in Admin > Settings. Set the meeting link manually.")
                    .SetProperty(b => b.UpdatedAt, now), ct);
            return 0;
        }

        var created = 0;
        foreach (var id in pending)
        {
            var claimed = await db.MockExamBookings.Where(b => b.Id == id && b.ZoomStatus == "pending" && b.Status == MockExamBookingStatuses.Confirmed)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.ZoomStatus, "creating").SetProperty(b => b.UpdatedAt, DateTimeOffset.UtcNow), ct);
            if (claimed != 1) continue;
            var booking = await db.MockExamBookings.FirstAsync(b => b.Id == id, ct);
            var reference = await db.MockExamSittings.AsNoTracking().Where(s => s.Id == booking.SittingId).Select(s => s.Reference).FirstOrDefaultAsync(ct);
            try
            {
                var meeting = await zoom.CreateMeetingAsync($"OET Speaking Mock {reference}", booking.StartUtc,
                    (int)Math.Ceiling((booking.EndUtc - booking.StartUtc).TotalMinutes), "UTC", ct);
                booking.ZoomMeetingId = meeting.MeetingId.ToString(CultureInfo.InvariantCulture);
                booking.ZoomJoinUrl = meeting.JoinUrl;
                booking.ZoomStartUrl = meeting.StartUrl;
                booking.ZoomPassword = meeting.Password;
                booking.ZoomStatus = "created";
                booking.ZoomError = null;
                created++;
                AddEvent(booking.SittingId, "zoom_created", "info", null, new { booking.Id });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                booking.ZoomAttempts++;
                booking.ZoomError = MockExamLedger.Fit($"{ex.GetType().Name}: {ex.Message}", 500);
                booking.ZoomStatus = booking.ZoomAttempts >= ZoomMaxAttempts ? "failed" : "pending";
                AddEvent(booking.SittingId, "zoom_failed", booking.ZoomStatus == "failed" ? "error" : "warning", null, new { booking.Id, booking.ZoomAttempts });
                logger.LogWarning(ex, "Mock Exam Centre Zoom creation failed for booking {BookingId}.", booking.Id);
            }
            booking.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        return created;
    }

    public sealed record MockExamMeetingRequest(string? JoinUrl, string? HostUrl, bool RetryAutomatic);

    public async Task<object> AdminSetMeetingAsync(string bookingId, string adminId, MockExamMeetingRequest request, CancellationToken ct)
    {
        var booking = await db.MockExamBookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct)
            ?? throw ApiException.NotFound("mock_exam_booking_not_found", "Appointment not found.");
        if (booking.Status != MockExamBookingStatuses.Confirmed)
            throw ApiException.Conflict("mock_exam_booking_state", "This appointment is not open.");
        var now = DateTimeOffset.UtcNow;
        if (request.RetryAutomatic)
        {
            booking.ZoomStatus = "pending";
            booking.ZoomAttempts = 0;
            booking.ZoomError = null;
        }
        else
        {
            static bool Valid(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;
            if (!Valid(request.JoinUrl) || !Valid(request.HostUrl))
                throw ApiException.Validation("mock_exam_meeting_url", "Give both the candidate join link and the host link (https).");
            booking.ZoomJoinUrl = request.JoinUrl!.Trim();
            booking.ZoomStartUrl = request.HostUrl!.Trim();
            booking.ZoomMeetingId = null;
            booking.ZoomStatus = "manual";
            booking.ZoomError = null;
        }
        booking.UpdatedAt = now;
        AddEvent(booking.SittingId, request.RetryAutomatic ? "zoom_retry_requested" : "zoom_set_manually", "info", adminId, new { booking.Id });
        await db.SaveChangesAsync(ct);
        return new { booking.Id, booking.ZoomStatus };
    }

    // ── Reminders, notices, escalation, expiry ──────────────────────────────────────────────────────────────────

    private static List<int> ReminderOffsets()
        => Tunables.MockExamsReminderOffsetsMinutes.Value
            .Select(v => int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : 0)
            .Where(m => m is > 0 and <= 10080)
            .Distinct()
            .OrderByDescending(m => m)
            .ToList();

    public async Task<int> QueueRemindersAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var offsets = ReminderOffsets();
        if (offsets.Count == 0) return 0;
        var horizon = now.AddMinutes(offsets.Max());
        var bookings = await db.MockExamBookings
            .Where(b => b.Status == MockExamBookingStatuses.Confirmed && b.StartUtc > now && b.StartUtc <= horizon)
            .ToListAsync(ct);
        var queued = 0;
        foreach (var booking in bookings)
        {
            var sentTokens = (booking.RemindersSent ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            var dueOffsets = offsets.Where(o => now >= booking.StartUtc.AddMinutes(-o) && !sentTokens.Contains(o.ToString(CultureInfo.InvariantCulture))).ToList();
            if (dueOffsets.Count == 0) continue;

            // Only the nearest due reminder is sent; earlier, missed ones are marked done so nobody gets two at once.
            var offset = dueOffsets.Min();
            var sitting = await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == booking.SittingId, ct);
            if (sitting is null) continue;
            var candidate = await db.Users.AsNoTracking().Where(u => u.Id == booking.UserId).Select(u => u.Email).FirstOrDefaultAsync(ct);
            var mentor = await db.ExpertUsers.AsNoTracking().Where(e => e.Id == booking.MentorUserId).Select(e => new { e.Email, e.Timezone }).FirstOrDefaultAsync(ct);
            var ticks = booking.StartUtc.UtcTicks;
            var when = offset >= 120 ? $"in {Math.Round(offset / 60.0)} hours" : $"in {offset} minutes";
            await QueueMessageAsync(sitting.Id, booking.Id, "reminder", $"reminder:{booking.Id}:{ticks}:{offset}:candidate", booking.UserId, candidate,
                "Reminder: your Speaking Mock appointment",
                $"Your Speaking Mock appointment ({sitting.Reference}) starts {when}, on {FormatLocal(booking.StartUtc, booking.CandidateTimezone)}.\n\n"
                + $"Open your Mock dashboard and use the Join Speaking Exam button (it opens 15 minutes before the start): {AppLink($"/mock-exams/sittings/{sitting.Id}")}",
                null, ct);
            await QueueMessageAsync(sitting.Id, booking.Id, "reminder", $"reminder:{booking.Id}:{ticks}:{offset}:mentor", booking.MentorUserId, mentor?.Email,
                "Reminder: Speaking Mock appointment",
                $"Speaking Mock appointment {sitting.Reference} ({sitting.Profession}) starts {when}, on {FormatLocal(booking.StartUtc, mentor?.Timezone)}.\n\n"
                + $"The role-play material and host link open in your Mock appointments 30 minutes before: {AppLink("/expert/mock-exams")}",
                null, ct);
            foreach (var o in dueOffsets) sentTokens.Add(o.ToString(CultureInfo.InvariantCulture));
            booking.RemindersSent = MockExamLedger.Fit(string.Join(';', sentTokens), 128);
            booking.UpdatedAt = now;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
            {
                // Every API process and the worker run this loop: another one queued the same reminder first and its row
                // stands (the unique dedupe key). Drop ours, keep the booking marked, and carry on with the next booking.
                foreach (var entry in db.ChangeTracker.Entries<MockExamMessage>().Where(e => e.State == EntityState.Added).ToList())
                {
                    entry.State = EntityState.Detached;
                }
                await db.SaveChangesAsync(ct);
            }
            queued++;
        }
        return queued;
    }

    /// <summary>New human assessments: tell the assessor(s) once.</summary>
    public async Task<int> NotifyNewAssessmentsAsync(CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-3);
        var fresh = await db.MockExamAssessments.AsNoTracking()
            .Where(a => a.State == MockExamAssessmentStates.Pending && a.CreatedAt > since)
            .ToListAsync(ct);
        var queued = 0;
        foreach (var a in fresh)
        {
            var sitting = await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == a.SittingId, ct);
            if (sitting is null) continue;
            var link = AppLink(a.Component == MockExamComponents.Writing ? $"/admin/mock-exams/assessments/{a.Id}" : $"/expert/mock-exams/assessments/{a.Id}");
            var recipients = a.Component == MockExamComponents.Writing
                ? Tunables.MockExamsPersonalAssessorEmails.Value.ToList()
                : await db.ExpertUsers.AsNoTracking().Where(e => e.Id == a.AssessorUserId).Select(e => e.Email).ToListAsync(ct);
            foreach (var email in recipients.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (await QueueMessageAsync(sitting.Id, null, "assessment_new", $"assessment_new:{a.Id}:{email.Trim().ToLowerInvariant()}", null, email,
                        a.Component == MockExamComponents.Writing ? "New Personal Writing Mock to assess" : "Speaking Mock assessment due",
                        $"Mock {sitting.Reference} ({sitting.Profession}) is waiting for your {a.Component} assessment. Due: {a.DueAt:yyyy-MM-dd HH:mm} UTC.\n\n{link}",
                        null, ct))
                {
                    queued++;
                }
            }
        }
        await db.SaveChangesAsync(ct);
        return queued;
    }

    /// <summary>Overdue human assessments, overdue automatic results and unconfirmed appointments raise one alert each.</summary>
    public async Task<int> EscalateOverdueAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var alerts = Tunables.MockExamsAlertEmails.Value.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var raised = 0;

        foreach (var a in await db.MockExamAssessments
                     .Where(x => (x.State == MockExamAssessmentStates.Pending || x.State == MockExamAssessmentStates.Draft) && x.DueAt < now && x.OverdueEscalatedAt == null)
                     .ToListAsync(ct))
        {
            a.OverdueEscalatedAt = now;
            a.UpdatedAt = now;
            AddEvent(a.SittingId, a.Component + "_assessment_overdue", "error", null, new { a.Id, a.DueAt });
            var recipients = new List<string>(alerts);
            if (a.Component == MockExamComponents.Writing) recipients.AddRange(Tunables.MockExamsPersonalAssessorEmails.Value);
            else
            {
                var mentorEmail = await db.ExpertUsers.AsNoTracking().Where(e => e.Id == a.AssessorUserId).Select(e => e.Email).FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(mentorEmail)) recipients.Add(mentorEmail);
            }
            foreach (var email in recipients.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                await QueueMessageAsync(a.SittingId, null, "assessment_overdue", $"assessment_overdue:{a.Id}:{email.Trim().ToLowerInvariant()}", null, email,
                    "OVERDUE: Mock assessment past its deadline",
                    $"The {a.Component} assessment {a.Id} was due at {a.DueAt:yyyy-MM-dd HH:mm} UTC and is not published.\n\n{AppLink("/admin/mock-exams")}", null, ct);
            }
            raised++;
        }

        var lateAutomatic = await db.MockExamSections.AsNoTracking()
            .Where(s => s.State == MockExamSectionStates.Assessing && s.AssessmentDueAt != null && s.AssessmentDueAt < now.AddMinutes(-30)
                && (s.Route == MockExamRoutes.WritingStandard || s.Route == MockExamRoutes.SpeakingVirtual))
            .Select(s => new { s.Id, s.SittingId, s.Component, s.AssessmentDueAt })
            .ToListAsync(ct);
        foreach (var s in lateAutomatic)
        {
            foreach (var email in alerts)
            {
                if (await QueueMessageAsync(s.SittingId, null, "result_overdue", $"result_overdue:{s.Id}:{email.Trim().ToLowerInvariant()}", null, email,
                        "OVERDUE: automatic Mock result is late",
                        $"The {s.Component} result of Mock section {s.Id} was due at {s.AssessmentDueAt:yyyy-MM-dd HH:mm} UTC. Check the sitting and rerun the assessment if it failed.\n\n{AppLink($"/admin/mock-exams/sittings/{s.SittingId}")}",
                        null, ct))
                {
                    raised++;
                }
            }
        }

        var unconfirmed = await db.MockExamBookings.AsNoTracking()
            .Where(b => b.Status == MockExamBookingStatuses.Confirmed && b.EndUtc < now.AddMinutes(-60))
            .Select(b => new { b.Id, b.SittingId, b.StartUtc })
            .ToListAsync(ct);
        foreach (var b in unconfirmed)
        {
            foreach (var email in alerts)
            {
                if (await QueueMessageAsync(b.SittingId, b.Id, "booking_unconfirmed", $"booking_unconfirmed:{b.Id}:{b.StartUtc.UtcTicks}:{email.Trim().ToLowerInvariant()}", null, email,
                        "Mock Speaking appointment not confirmed",
                        $"The Speaking Mock appointment {b.Id} ({b.StartUtc:yyyy-MM-dd HH:mm} UTC) has ended but the mentor has not confirmed completion, a no-show or an incomplete session.\n\n{AppLink($"/admin/mock-exams/sittings/{b.SittingId}")}",
                        null, ct))
                {
                    raised++;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return raised;
    }

    /// <summary>
    /// Speaking that was never taken (no appointment, nothing started) once the entitlement behind it has expired is
    /// closed as Not Completed, so the Mock issues its incomplete summary instead of waiting for ever.
    /// </summary>
    public async Task<int> ExpireUntakenSpeakingAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var waiting = await db.MockExamSittings.AsNoTracking()
            .Where(s => s.State == MockExamSittingStates.AwaitingSpeaking)
            .Select(s => new { s.Id, s.SpeakingRoute })
            .Take(500)
            .ToListAsync(ct);
        var closed = 0;
        foreach (var s in waiting)
        {
            var speaking = await db.MockExamSections.FirstOrDefaultAsync(x => x.SittingId == s.Id && x.Component == MockExamComponents.Speaking, ct);
            if (speaking is null || speaking.State != MockExamSectionStates.Ready) continue;
            if (await db.MockExamBookings.AnyAsync(b => b.SittingId == s.Id && b.Status == MockExamBookingStatuses.Confirmed, ct)) continue;
            var kind = s.SpeakingRoute == MockExamRoutes.SpeakingMentor ? MockExamEntitlementKinds.SpeakingMentor : MockExamEntitlementKinds.FullMock;
            var lotId = await db.MockExamEntitlementUses.AsNoTracking().Where(u => u.SittingId == s.Id && u.Kind == kind).Select(u => u.LotId).FirstOrDefaultAsync(ct);
            if (lotId is null) continue;
            var expires = await db.MockExamEntitlementLots.AsNoTracking().Where(l => l.Id == lotId).Select(l => l.ExpiresAt).FirstOrDefaultAsync(ct);
            if (expires is null || expires > now) continue;

            speaking.State = MockExamSectionStates.NotCompleted;
            speaking.FailureReason = "Not Completed - Speaking was not taken before the Mock package expired.";
            speaking.UpdatedAt = now;
            if (kind == MockExamEntitlementKinds.SpeakingMentor)
                await MockExamLedger.ForfeitAsync(db, s.Id, kind, "expired before Speaking was taken", now, ct);
            AddEvent(s.Id, "speaking_expired", "warning", null, new { expires });
            await db.SaveChangesAsync(ct);
            await SyncSittingAsync(s.Id, ct);
            closed++;
        }
        return closed;
    }

    /// <summary>Brings every open sitting forward (timers, scores, publication). Returns how many were looked at.</summary>
    public async Task<int> SyncOpenSittingsAsync(CancellationToken ct)
    {
        var ids = await db.MockExamSittings.AsNoTracking()
            .Where(s => s.State == MockExamSittingStates.Selected || s.State == MockExamSittingStates.InProgress
                || s.State == MockExamSittingStates.AwaitingSpeaking || s.State == MockExamSittingStates.AwaitingResults)
            .OrderBy(s => s.UpdatedAt)
            .Select(s => s.Id)
            .Take(300)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            try
            {
                await SyncSittingAsync(id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Mock Exam Centre sync failed for sitting {SittingId}.", id);
                db.ChangeTracker.Clear();
            }
        }
        return ids.Count;
    }
}

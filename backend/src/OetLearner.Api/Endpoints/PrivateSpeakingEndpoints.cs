using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

public static class PrivateSpeakingEndpoints
{
    public static IEndpointRouteBuilder MapPrivateSpeakingEndpoints(this IEndpointRouteBuilder app)
    {
        // ── Learner Routes ──────────────────────────────────────────────
        var learner = app.MapGroup("/v1/private-speaking").RequireAuthorization("LearnerOnly");

        learner.MapGet("/config", async (PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var config = await svc.GetConfigAsync(ct);
            return Results.Ok(new
            {
                config.IsEnabled,
                config.DefaultPriceMinorUnits,
                config.Currency,
                config.DefaultSlotDurationMinutes,
                config.MinBookingLeadTimeHours,
                config.MaxBookingAdvanceDays,
                config.CancellationWindowHours,
                config.AllowReschedule,
                config.RescheduleWindowHours,
                config.ReservationTimeoutMinutes,
                // B9: false when no LiveKit provider is configured — the UI shows
                // "Live tutor sessions are temporarily unavailable." and slot/booking
                // endpoints answer 503 tutor_rooms_unavailable.
                liveRoomsAvailable = svc.LiveRoomsAvailable
            });
        });

        learner.MapGet("/tutors", async (
            PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var profiles = await svc.ListTutorProfilesAsync(activeOnly: true, ct);
            return Results.Ok(profiles.Select(p => new
            {
                p.Id, p.DisplayName, p.Bio, p.Timezone,
                p.PriceOverrideMinorUnits, p.SlotDurationOverrideMinutes,
                p.SpecialtiesJson, p.AverageRating, p.TotalSessions
            }));
        });

        learner.MapGet("/tutors/{tutorProfileId}/slots", async (
            string tutorProfileId,
            [FromQuery] string from,
            [FromQuery] string to,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            if (!DateOnly.TryParse(from, out var fromDate) || !DateOnly.TryParse(to, out var toDate))
                return new ApiErrorResult(400, "private_speaking_invalid_date", "Invalid date format. Use yyyy-MM-dd.");

            if (toDate < fromDate)
                return new ApiErrorResult(400, "private_speaking_invalid_date_range", "'to' must be >= 'from'.");

            if ((toDate.ToDateTime(default) - fromDate.ToDateTime(default)).TotalDays > 30)
                return new ApiErrorResult(400, "private_speaking_date_range_too_long", "Date range must not exceed 30 days.");

            // tutorProfileId "any" returns the union of every active tutor's slots.
            var slots = await svc.GetLearnerSlotsAsync(tutorProfileId, fromDate, toDate, ct);
            return Results.Ok(slots);
        });

        learner.MapGet("/slots", async (
            [FromQuery] string from,
            [FromQuery] string to,
            PrivateSpeakingService svc, CancellationToken ct) =>
        {
            if (!DateOnly.TryParse(from, out var fromDate) || !DateOnly.TryParse(to, out var toDate))
                return new ApiErrorResult(400, "private_speaking_invalid_date", "Invalid date format. Use yyyy-MM-dd.");
            if ((toDate.ToDateTime(default) - fromDate.ToDateTime(default)).TotalDays > 30)
                return new ApiErrorResult(400, "private_speaking_date_range_too_long", "Date range must not exceed 30 days.");

            var slots = await svc.GetLearnerSlotsAsync(null, fromDate, toDate, ct);
            return Results.Ok(slots);
        });

        learner.MapPost("/bookings", async (
            HttpContext http,
            CreatePrivateSpeakingBookingRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var userId = http.UserId();
            var result = await svc.CreateBookingAndCheckoutAsync(
                userId, req.TutorProfileId,
                req.SessionStartUtc, req.DurationMinutes,
                req.LearnerTimezone, req.LearnerNotes,
                req.ProfessionTrack,
                req.IdempotencyKey, req.SessionFormat, ct,
                req.PaymentMethod);

            if (!result.Success)
                return new ApiErrorResult(400, "private_speaking_booking_rejected", result.Error ?? "The booking could not be created.");

            return Results.Ok(new
            {
                result.BookingId,
                result.CheckoutSessionId,
                result.CheckoutUrl,
                result.EntitlementUsed,
                result.SpeakingSessionsRemaining
            });
        });

        learner.MapGet("/bookings", async (
            HttpContext http,
            [FromQuery] string? status,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var bookings = await svc.GetLearnerBookingsAsync(http.UserId(), status, ct);
            return Results.Ok(bookings.Select(b => MapBookingSummary(b, svc.LiveRoomsAvailable)));
        });

        learner.MapGet("/bookings/{bookingId}", async (
            HttpContext http,
            string bookingId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var booking = await svc.GetBookingAsync(bookingId, ct);
            if (booking is null || booking.LearnerUserId != http.UserId())
                return new ApiErrorResult(404, "NOT_FOUND", "Booking not found.");

            return Results.Ok(MapLearnerBookingDetailResponse(booking, svc.LiveRoomsAvailable));
        });

        learner.MapPost("/bookings/{bookingId}/cancel", async (
            HttpContext http,
            string bookingId,
            CancelBookingRequest? req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var (success, error) = await svc.CancelBookingAsync(
                bookingId, http.UserId(), "learner", req?.Reason, ct);
            return success
                ? Results.Ok(new { cancelled = true })
                : new ApiErrorResult(400, "private_speaking_cancel_rejected", error ?? "The booking could not be cancelled.");
        });

        learner.MapPost("/bookings/{bookingId}/reschedule", async (
            HttpContext http,
            string bookingId,
            ReschedulePrivateSpeakingBookingRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var result = await svc.RescheduleBookingAsync(
                bookingId,
                http.UserId(),
                req.SessionStartUtc,
                req.LearnerTimezone,
                req.LearnerNotes,
                req.IdempotencyKey,
                ct);

            return result.Success
                ? Results.Ok(new
                {
                    result.BookingId,
                    result.EntitlementUsed,
                    result.SpeakingSessionsRemaining,
                    result.CheckoutSessionId,
                    result.CheckoutUrl
                })
                : new ApiErrorResult(400, "private_speaking_reschedule_rejected", result.Error ?? "The booking could not be rescheduled.");
        });

        learner.MapPost("/bookings/{bookingId}/join-token", (
            string bookingId) => Results.Json(
                new
                {
                    code = "livekit_required",
                    message = "Private Speaking uses the canonical LiveKit room. Use the Speaking exam entry point.",
                    bookingId,
                },
                statusCode: StatusCodes.Status410Gone));

        learner.MapGet("/bookings/{bookingId}/calendar.ics", async (
            HttpContext http,
            string bookingId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var invite = await svc.BuildCalendarInviteAsync(bookingId, http.UserId(), "learner", ct);
            return Results.File(Encoding.UTF8.GetBytes(invite.Content), invite.ContentType, invite.FileName);
        });

        learner.MapPost("/bookings/{bookingId}/rate", async (
            HttpContext http,
            string bookingId,
            RateSessionRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            if (req.Rating is < 1 or > 5)
                return new ApiErrorResult(400, "private_speaking_invalid_rating", "Rating must be 1-5.");

            try
            {
                await svc.RateSessionAsync(bookingId, http.UserId(), req.Rating, req.Feedback, ct);
                return Results.Ok(new { rated = true });
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "private_speaking_rating_rejected", ApiErrorResult.SafeMessage(ex, "The session could not be rated.")) { Exception = ex };
            }
        });

        // ── Expert Routes ───────────────────────────────────────────────
        var expert = app.MapGroup("/v1/expert/private-speaking").RequireAuthorization("ExpertOnly");

        expert.MapGet("/profile", async (
            HttpContext http,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            // Returns 200 with `null` body when the expert has not yet created a tutor profile.
            // Previous behaviour was 404 NO_PROFILE, which produced noisy DevTools errors and
            // forced every caller to handle the error path. Callers should now branch on `=== null`.
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            if (profile is null) return Results.Ok((object?)null);
            return Results.Ok(new
            {
                profile.Id, profile.DisplayName, profile.Bio, profile.Timezone,
                profile.PriceOverrideMinorUnits, profile.SlotDurationOverrideMinutes,
                profile.SpecialtiesJson, profile.IsActive,
                profile.AverageRating, profile.TotalSessions
            });
        });

        expert.MapGet("/sessions", async (
            HttpContext http,
            [FromQuery] string? status,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var bookings = await svc.GetExpertBookingsAsync(http.UserId(), status, ct);
            return Results.Ok(bookings.Select(MapExpertBookingResponse));
        });

        expert.MapGet("/sessions/{bookingId}", async (
            HttpContext http,
            string bookingId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var booking = await svc.GetBookingAsync(bookingId, ct);
            if (booking is null) return new ApiErrorResult(404, "NOT_FOUND", "Booking not found.");

            // Verify this expert owns the linked profile
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            if (profile is null || booking.TutorProfileId != profile.Id)
                return new ApiErrorResult(404, "NOT_FOUND", "Booking not found.");

            return Results.Ok(MapExpertBookingDetailResponse(booking));
        });

        expert.MapPost("/sessions/{bookingId}/cancel", async (
            HttpContext http,
            string bookingId,
            CancelBookingRequest? req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            // Verify this expert owns the session via their tutor profile
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            if (profile is null) return new ApiErrorResult(404, "NO_PROFILE", "Tutor profile not found.");

            var booking = await svc.GetBookingAsync(bookingId, ct);
            if (booking is null || booking.TutorProfileId != profile.Id)
                return new ApiErrorResult(404, "NOT_FOUND", "Booking not found.");

            var (success, error) = await svc.CancelBookingAsync(
                bookingId, http.UserId(), "expert", req?.Reason, ct);
            return success
                ? Results.Ok(new { cancelled = true })
                : new ApiErrorResult(400, "private_speaking_cancel_rejected", error ?? "The booking could not be cancelled.");
        });

        expert.MapPost("/sessions/{bookingId}/mark-no-show", async (
            HttpContext http,
            string bookingId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            // Verify this expert owns the session via their tutor profile.
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            if (profile is null) return new ApiErrorResult(404, "NO_PROFILE", "Tutor profile not found.");

            var booking = await svc.GetBookingAsync(bookingId, ct);
            if (booking is null || booking.TutorProfileId != profile.Id)
                return new ApiErrorResult(404, "NOT_FOUND", "Booking not found.");

            var (success, error) = await svc.MarkNoShowAsync(
                bookingId, http.UserId(), "expert", ct);
            return success
                ? Results.Ok(new { noShow = true })
                : new ApiErrorResult(400, "private_speaking_no_show_rejected", error ?? "The booking could not be marked as a no-show.");
        });

        expert.MapPost("/sessions/{bookingId}/join-token", (
            string bookingId) => Results.Json(
                new
                {
                    code = "livekit_required",
                    message = "Private Speaking uses the canonical LiveKit room. Use the Speaking exam entry point.",
                    bookingId,
                },
                statusCode: StatusCodes.Status410Gone));

        expert.MapGet("/sessions/{bookingId}/calendar.ics", async (
            HttpContext http,
            string bookingId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var invite = await svc.BuildCalendarInviteAsync(bookingId, http.UserId(), "expert", ct);
            return Results.File(Encoding.UTF8.GetBytes(invite.Content), invite.ContentType, invite.FileName);
        });

        expert.MapGet("/calendar/status", async (
            HttpContext http,
            PrivateSpeakingCalendarService calendarService,
            CancellationToken ct) =>
        {
            var status = await calendarService.GetStatusAsync(http.UserId(), ct);
            return Results.Ok(status);
        });

        expert.MapPost("/calendar/google/connect", async (
            HttpContext http,
            PrivateSpeakingCalendarService calendarService,
            CancellationToken ct) =>
        {
            var result = await calendarService.BuildGoogleConnectUrlAsync(http.UserId(), ct);
            return Results.Ok(result);
        });

        expert.MapGet("/calendar/google/callback", async (
            [FromQuery] string? code,
            [FromQuery] string? state,
            [FromQuery] string? error,
            PrivateSpeakingCalendarService calendarService,
            OetLearner.Api.Services.Companion.ICompanionCalendarService learnerCalendar,
            PlatformLinkService platformLinks,
            CancellationToken ct) =>
        {
            // One redirect URI is registered with Google for both calendars; the signed state says whose it is.
            var learnerFlow = !string.IsNullOrWhiteSpace(state) && learnerCalendar.OwnsState(state);
            if (!string.IsNullOrWhiteSpace(error) || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
            {
                return Results.Redirect(platformLinks.BuildWebUrl(learnerFlow
                    ? "/study-plan/calendar?googleCalendar=error"
                    : "/expert/private-speaking?calendar=error"));
            }

            if (learnerFlow)
            {
                try
                {
                    await learnerCalendar.CompleteCallbackAsync(code, state, ct);
                    return Results.Redirect(platformLinks.BuildWebUrl("/study-plan/calendar?googleCalendar=connected"));
                }
                catch (ApiException)
                {
                    return Results.Redirect(platformLinks.BuildWebUrl("/study-plan/calendar?googleCalendar=error"));
                }
            }

            await calendarService.CompleteGoogleConnectCallbackAsync(code, state, ct);
            return Results.Redirect(platformLinks.BuildWebUrl("/expert/private-speaking?calendar=connected"));
        }).AllowAnonymous();

        expert.MapDelete("/calendar", async (
            HttpContext http,
            PrivateSpeakingCalendarService calendarService,
            CancellationToken ct) =>
        {
            await calendarService.DisconnectAsync(http.UserId(), ct);
            return Results.Ok(new { disconnected = true });
        });

        expert.MapGet("/availability", async (
            HttpContext http,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            // If the expert has not yet created a tutor profile, there are by
            // definition no availability rules. Return an empty list (200)
            // instead of 404 NO_PROFILE to keep the UI quiet on first visit.
            if (profile is null) return Results.Ok(Array.Empty<object>());

            var rules = await svc.GetAvailabilityRulesAsync(profile.Id, ct);
            return Results.Ok(rules.Select(r => new
            {
                r.Id, r.DayOfWeek, r.StartTime, r.EndTime,
                r.EffectiveFrom, r.EffectiveTo, r.IsActive
            }));
        });

        expert.MapPost("/availability", async (
            HttpContext http,
            CreateAvailabilityRuleRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            if (profile is null) return new ApiErrorResult(404, "NO_PROFILE", "Tutor profile not found.");

            var rule = await svc.CreateAvailabilityRuleAsync(profile.Id, req.DayOfWeek,
                req.StartTime, req.EndTime,
                req.EffectiveFrom, req.EffectiveTo, http.UserId(), ct);
            return Results.Created($"/v1/expert/private-speaking/availability/{rule.Id}", new
            {
                rule.Id, rule.DayOfWeek, rule.StartTime, rule.EndTime,
                rule.EffectiveFrom, rule.EffectiveTo, rule.IsActive
            });
        });

        expert.MapPut("/availability/{ruleId}", async (
            HttpContext http,
            string ruleId,
            UpdateAvailabilityRuleRequest req,
            PrivateSpeakingService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            if (profile is null) return new ApiErrorResult(404, "NO_PROFILE", "Tutor profile not found.");

            // Verify the rule belongs to this expert's tutor profile.
            var owned = await db.PrivateSpeakingAvailabilityRules
                .AnyAsync(r => r.Id == ruleId && r.TutorProfileId == profile.Id, ct);
            if (!owned) return new ApiErrorResult(404, "NOT_FOUND", "Availability rule not found.");

            try
            {
                var rule = await svc.UpdateAvailabilityRuleAsync(
                    ruleId, req.DayOfWeek, req.StartTime, req.EndTime,
                    req.EffectiveFrom, req.EffectiveTo, req.IsActive, http.UserId(), ct);
                return Results.Ok(new
                {
                    rule.Id, rule.DayOfWeek, rule.StartTime, rule.EndTime,
                    rule.EffectiveFrom, rule.EffectiveTo, rule.IsActive
                });
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "private_speaking_availability_update_rejected", ApiErrorResult.SafeMessage(ex, "The availability rule could not be updated.")) { Exception = ex };
            }
        });

        expert.MapDelete("/availability/{ruleId}", async (
            HttpContext http,
            string ruleId,
            PrivateSpeakingService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var profile = await svc.GetTutorProfileByExpertIdAsync(http.UserId(), ct);
            if (profile is null) return new ApiErrorResult(404, "NO_PROFILE", "Tutor profile not found.");

            var rule = await db.PrivateSpeakingAvailabilityRules
                .FirstOrDefaultAsync(r => r.Id == ruleId && r.TutorProfileId == profile.Id, ct);
            if (rule is null) return new ApiErrorResult(404, "NOT_FOUND", "Availability rule not found.");

            db.PrivateSpeakingAvailabilityRules.Remove(rule);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { deleted = true });
        });

        // ── Admin Routes ────────────────────────────────────────────────
        var admin = app.MapGroup("/v1/admin/private-speaking")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        // Config management
        admin.MapGet("/config", async (PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var config = await svc.GetConfigAsync(ct);
            return Results.Ok(config);
        }).WithAdminRead("AdminReviewOps");

        admin.MapPut("/config", async (
            HttpContext http,
            UpdatePrivateSpeakingConfigRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var config = await svc.UpdateConfigAsync(c =>
            {
                if (req.IsEnabled.HasValue) c.IsEnabled = req.IsEnabled.Value;
                if (req.DefaultPriceMinorUnits.HasValue) c.DefaultPriceMinorUnits = req.DefaultPriceMinorUnits.Value;
                if (req.Currency is not null) c.Currency = req.Currency;
                if (req.DefaultSlotDurationMinutes.HasValue) c.DefaultSlotDurationMinutes = req.DefaultSlotDurationMinutes.Value;
                if (req.BufferMinutesBetweenSlots.HasValue) c.BufferMinutesBetweenSlots = req.BufferMinutesBetweenSlots.Value;
                if (req.MinBookingLeadTimeHours.HasValue) c.MinBookingLeadTimeHours = req.MinBookingLeadTimeHours.Value;
                if (req.MaxBookingAdvanceDays.HasValue) c.MaxBookingAdvanceDays = req.MaxBookingAdvanceDays.Value;
                if (req.CancellationWindowHours.HasValue) c.CancellationWindowHours = req.CancellationWindowHours.Value;
                if (req.AllowReschedule.HasValue) c.AllowReschedule = req.AllowReschedule.Value;
                if (req.RescheduleWindowHours.HasValue) c.RescheduleWindowHours = req.RescheduleWindowHours.Value;
                if (req.ReservationTimeoutMinutes.HasValue) c.ReservationTimeoutMinutes = req.ReservationTimeoutMinutes.Value;
                if (req.ReminderOffsetsHoursJson is not null) c.ReminderOffsetsHoursJson = req.ReminderOffsetsHoursJson;
                if (req.ReminderOffsetsMinutesJson is not null) c.ReminderOffsetsMinutesJson = req.ReminderOffsetsMinutesJson;
                if (req.RescheduleFreeWindowHours.HasValue) c.RescheduleFreeWindowHours = req.RescheduleFreeWindowHours.Value;
                // The booking workflow has no same-day penalty tier. Keep the
                // persisted value at zero even if an old admin client submits it.
                c.RescheduleSameDayPenaltyPercent = 0;
            }, http.UserId(), ct);
            return Results.Ok(config);
        }).WithAdminWrite("AdminReviewOps");

        // Dashboard stats
        admin.MapGet("/stats", async (PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var stats = await svc.GetDashboardStatsAsync(ct);
            return Results.Ok(stats);
        }).WithAdminRead("AdminReviewOps");

        // Tutor profile management
        admin.MapGet("/tutors", async (
            [FromQuery] bool? activeOnly,
            PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var profiles = await svc.ListTutorProfilesAsync(activeOnly, ct);
            return Results.Ok(profiles);
        }).WithAdminRead("AdminReviewOps");

        admin.MapGet("/tutors/{profileId}", async (
            string profileId, PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var profile = await svc.GetTutorProfileAsync(profileId, ct);
            return profile is null
                ? new ApiErrorResult(404, "NOT_FOUND", "Tutor profile not found.")
                : Results.Ok(profile);
        }).WithAdminRead("AdminReviewOps");

        admin.MapPost("/tutors", async (
            HttpContext http,
            CreateTutorProfileRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            try
            {
                var profile = await svc.CreateTutorProfileAsync(
                    req.ExpertUserId, req.DisplayName, req.Timezone, req.Bio,
                    req.PriceOverrideMinorUnits, req.SlotDurationOverrideMinutes,
                    req.SpecialtiesJson ?? "[]", http.UserId(), ct);
                return Results.Ok(profile);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "private_speaking_tutor_create_rejected", ApiErrorResult.SafeMessage(ex, "The tutor profile could not be created.")) { Exception = ex };
            }
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPut("/tutors/{profileId}", async (
            HttpContext http,
            string profileId,
            UpdateTutorProfileRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            try
            {
                var profile = await svc.UpdateTutorProfileAsync(profileId, p =>
                {
                    if (req.DisplayName is not null) p.DisplayName = req.DisplayName;
                    if (req.Bio is not null) p.Bio = req.Bio;
                    if (req.Timezone is not null) p.Timezone = req.Timezone;
                    if (req.PriceOverrideMinorUnits.HasValue) p.PriceOverrideMinorUnits = req.PriceOverrideMinorUnits;
                    if (req.SlotDurationOverrideMinutes.HasValue) p.SlotDurationOverrideMinutes = req.SlotDurationOverrideMinutes;
                    if (req.SpecialtiesJson is not null) p.SpecialtiesJson = req.SpecialtiesJson;
                    if (req.IsActive.HasValue) p.IsActive = req.IsActive.Value;
                }, http.UserId(), ct);
                return Results.Ok(profile);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "private_speaking_tutor_update_rejected", ApiErrorResult.SafeMessage(ex, "The tutor profile could not be updated.")) { Exception = ex };
            }
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPost("/tutors/{profileId}/calibration-override", async (
            HttpContext http,
            string profileId,
            TutorCalibrationOverrideRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var result = await svc.CreateTutorCalibrationOverrideAsync(
                profileId,
                http.UserId(),
                req.Reason,
                req.ExpiresAt,
                ct);
            return Results.Ok(result);
        }).WithAdminWrite("AdminReviewOps");

        // Availability rule management
        admin.MapGet("/tutors/{profileId}/availability", async (
            string profileId, PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var rules = await svc.GetAvailabilityRulesAsync(profileId, ct);
            return Results.Ok(rules);
        }).WithAdminRead("AdminReviewOps");

        admin.MapPost("/tutors/{profileId}/availability", async (
            HttpContext http,
            string profileId,
            CreateAvailabilityRuleRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var rule = await svc.CreateAvailabilityRuleAsync(
                profileId, req.DayOfWeek, req.StartTime, req.EndTime,
                req.EffectiveFrom, req.EffectiveTo, http.UserId(), ct);
            return Results.Ok(rule);
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPut("/tutors/{profileId}/availability/{ruleId}", async (
            HttpContext http,
            string profileId, string ruleId,
            UpdateAvailabilityRuleRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            try
            {
                var rule = await svc.UpdateAvailabilityRuleAsync(
                    ruleId, req.DayOfWeek, req.StartTime, req.EndTime,
                    req.EffectiveFrom, req.EffectiveTo, req.IsActive, http.UserId(), ct);
                return Results.Ok(rule);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "private_speaking_availability_update_rejected", ApiErrorResult.SafeMessage(ex, "The availability rule could not be updated.")) { Exception = ex };
            }
        }).WithAdminWrite("AdminReviewOps");

        admin.MapDelete("/tutors/{profileId}/availability/{ruleId}", async (
            HttpContext http,
            string profileId, string ruleId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            try
            {
                await svc.DeleteAvailabilityRuleAsync(ruleId, http.UserId(), ct);
                return Results.Ok(new { deleted = true });
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "private_speaking_availability_delete_rejected", ApiErrorResult.SafeMessage(ex, "The availability rule could not be deleted.")) { Exception = ex };
            }
        }).WithAdminWrite("AdminReviewOps");

        // Overrides management
        admin.MapGet("/tutors/{profileId}/overrides", async (
            string profileId,
            [FromQuery] string? from,
            [FromQuery] string? to,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            DateOnly? fromDate = from is not null ? DateOnly.Parse(from) : null;
            DateOnly? toDate = to is not null ? DateOnly.Parse(to) : null;
            var overrides = await svc.GetOverridesAsync(profileId, fromDate, toDate, ct);
            return Results.Ok(overrides);
        }).WithAdminRead("AdminReviewOps");

        admin.MapPost("/tutors/{profileId}/overrides", async (
            HttpContext http,
            string profileId,
            CreateOverrideRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var over = await svc.CreateOverrideAsync(
                profileId, req.Date, req.OverrideType,
                req.StartTime, req.EndTime, req.Reason,
                http.UserId(), ct);
            return Results.Ok(over);
        }).WithAdminWrite("AdminReviewOps");

        admin.MapDelete("/tutors/{profileId}/overrides/{overrideId}", async (
            HttpContext http,
            string profileId, string overrideId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            try
            {
                await svc.DeleteOverrideAsync(overrideId, http.UserId(), ct);
                return Results.Ok(new { deleted = true });
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "private_speaking_override_delete_rejected", ApiErrorResult.SafeMessage(ex, "The availability override could not be deleted.")) { Exception = ex };
            }
        }).WithAdminWrite("AdminReviewOps");

        // Booking management
        admin.MapGet("/bookings", async (
            [FromQuery] string? tutorProfileId,
            [FromQuery] string? status,
            [FromQuery] string? learnerId,
            [FromQuery] string? from,
            [FromQuery] string? to,
            [FromQuery] int page,
            [FromQuery] int pageSize,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            if (page < 1) page = 1;
            if (pageSize is < 1 or > 100) pageSize = 20;
            DateOnly? fromDate = from is not null ? DateOnly.Parse(from) : null;
            DateOnly? toDate = to is not null ? DateOnly.Parse(to) : null;

            var bookings = await svc.GetAllBookingsAsync(
                tutorProfileId, status, learnerId, fromDate, toDate, page, pageSize, ct);
            var total = await svc.GetBookingCountAsync(tutorProfileId, status, ct);

            return Results.Ok(new
            {
                items = bookings.Select(MapAdminBookingResponse),
                total,
                page,
                pageSize,
                totalPages = (int)Math.Ceiling((double)total / pageSize)
            });
        }).WithAdminRead("AdminReviewOps");

        admin.MapGet("/bookings/export", async (
            [FromQuery] string? tutorProfileId,
            [FromQuery] string? status,
            [FromQuery] string? learnerId,
            [FromQuery] string? from,
            [FromQuery] string? to,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            DateOnly? fromDate = null;
            DateOnly? toDate = null;
            if (from is not null)
            {
                if (!DateOnly.TryParse(from, out var parsedFrom))
                    return new ApiErrorResult(400, "private_speaking_invalid_date", "Invalid 'from' date. Use yyyy-MM-dd.");
                fromDate = parsedFrom;
            }
            if (to is not null)
            {
                if (!DateOnly.TryParse(to, out var parsedTo))
                    return new ApiErrorResult(400, "private_speaking_invalid_date", "Invalid 'to' date. Use yyyy-MM-dd.");
                toDate = parsedTo;
            }

            var csv = await svc.ExportBookingsCsvAsync(
                tutorProfileId, status, learnerId, fromDate, toDate, ct);
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv", "speaking-bookings.csv");
        }).WithAdminRead("AdminReviewOps");

        admin.MapGet("/bookings/{bookingId}", async (
            string bookingId, PrivateSpeakingService svc, CancellationToken ct) =>
        {
            var booking = await svc.GetBookingAsync(bookingId, ct);
            return booking is null
                ? new ApiErrorResult(404, "NOT_FOUND", "Booking not found.")
                : Results.Ok(MapAdminBookingDetailResponse(booking));
        }).WithAdminRead("AdminReviewOps");

        admin.MapPut("/bookings/{bookingId}", async (
            HttpContext http,
            string bookingId,
            AdminEditBookingRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var booking = await svc.AdminEditBookingAsync(
                bookingId, http.UserId(),
                req.SessionStartUtc, req.DurationMinutes,
                req.ProfessionTrack, req.TutorNotes, ct);
            return booking is null
                ? new ApiErrorResult(404, "NOT_FOUND", "Booking not found.")
                : Results.Ok(MapAdminBookingDetailResponse(booking));
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPost("/bookings/{bookingId}/cancel", async (
            HttpContext http,
            string bookingId,
            CancelBookingRequest? req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var (success, error) = await svc.CancelBookingAsync(
                bookingId, http.UserId(), "admin", req?.Reason, ct);
            return success
                ? Results.Ok(new { cancelled = true })
                : new ApiErrorResult(400, "private_speaking_cancel_rejected", error ?? "The booking could not be cancelled.");
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPost("/bookings/{bookingId}/complete", async (
            HttpContext http,
            string bookingId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            await svc.MarkSessionCompletedAsync(bookingId, http.UserId(), ct);
            return Results.Ok(new { completed = true });
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPost("/bookings/{bookingId}/retry-zoom", async (
            string bookingId) => Results.Json(
                new
                {
                    code = "livekit_authoritative",
                    message = "Zoom provisioning is retired for Private Speaking. LiveKit room lifecycle is authoritative.",
                    bookingId,
                },
                statusCode: StatusCodes.Status410Gone)).WithAdminWrite("AdminReviewOps");

        admin.MapPost("/bookings/{bookingId}/override-refund", async (
            HttpContext http,
            string bookingId,
            OverrideRefundRequest? req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var (success, error) = await svc.OverrideRefundAsync(
                bookingId, http.UserId(), req?.AmountMinorUnits, req?.Reason, ct);
            return success
                ? Results.Ok(new { refunded = true })
                : new ApiErrorResult(400, "private_speaking_refund_rejected", error ?? "The refund could not be completed.");
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPost("/bookings/{bookingId}/manual-reschedule", async (
            HttpContext http,
            string bookingId,
            AdminManualRescheduleRequest req,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var (success, error) = await svc.AdminManualRescheduleAsync(
                bookingId, http.UserId(), req.NewSessionStartUtc, req.Reason, ct);
            return success
                ? Results.Ok(new { rescheduled = true })
                : new ApiErrorResult(400, "private_speaking_reschedule_rejected", error ?? "The booking could not be rescheduled.");
        }).WithAdminWrite("AdminReviewOps");

        admin.MapPost("/bookings/{bookingId}/mark-no-show", async (
            HttpContext http,
            string bookingId,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            var (success, error) = await svc.MarkNoShowAsync(
                bookingId, http.UserId(), "admin", ct);
            return success
                ? Results.Ok(new { noShow = true })
                : new ApiErrorResult(400, "private_speaking_no_show_rejected", error ?? "The booking could not be marked as a no-show.");
        }).WithAdminWrite("AdminReviewOps");

        // Audit logs
        admin.MapGet("/audit-logs", async (
            [FromQuery] string? bookingId,
            [FromQuery] int page,
            [FromQuery] int pageSize,
            PrivateSpeakingService svc,
            CancellationToken ct) =>
        {
            if (page < 1) page = 1;
            if (pageSize is < 1 or > 100) pageSize = 50;
            var logs = await svc.GetAuditLogsAsync(bookingId, page, pageSize, ct);
            return Results.Ok(logs);
        }).WithAdminRead("AdminReviewOps");

        return app;
    }

    // ── Response Mappers ────────────────────────────────────────────────

    private static string PresentBookingStatus(PrivateSpeakingBookingStatus status)
        => status is PrivateSpeakingBookingStatus.ZoomPending or PrivateSpeakingBookingStatus.ZoomCreated
            ? nameof(PrivateSpeakingBookingStatus.Confirmed)
            : status.ToString();

    private static object MapExpertBookingResponse(PrivateSpeakingBooking b) => MapBookingSummary(b);

    private static object MapAdminBookingResponse(PrivateSpeakingBooking b) => new
    {
        b.Id,
        b.LearnerUserId,
        b.TutorProfileId,
        tutorName = b.TutorProfile?.DisplayName,
        status = PresentBookingStatus(b.Status),
        b.SessionStartUtc,
        b.DurationMinutes,
        b.TutorTimezone,
        b.LearnerTimezone,
        b.PriceMinorUnits,
        b.Currency,
        b.ProfessionTrack,
        b.PaymentStatus,
        b.RefundIssued,
        b.RefundAmountMinorUnits,
        b.PenaltyAmountMinorUnits,
        b.EntitlementConsumed,
        b.EntitlementRestoredAt,
        b.RescheduledFromBookingId,
        b.RescheduledToBookingId,
        b.GoogleCalendarSyncStatus,
        b.CreatedAt
    };

    private static object MapBookingSummary(PrivateSpeakingBooking b, bool? liveRoomsAvailable = null) => new
    {
        b.Id,
        b.LearnerUserId,
        b.TutorProfileId,
        tutorName = b.TutorProfile?.DisplayName,
        status = PresentBookingStatus(b.Status),
        b.SessionStartUtc,
        b.DurationMinutes,
        b.TutorTimezone,
        b.LearnerTimezone,
        b.PriceMinorUnits,
        b.Currency,
        b.ProfessionTrack,
        b.PaymentStatus,
        b.RefundIssued,
        b.RefundAmountMinorUnits,
        b.PenaltyAmountMinorUnits,
        b.EntitlementConsumed,
        b.EntitlementRestoredAt,
        b.RescheduledFromBookingId,
        b.RescheduledToBookingId,
        b.GoogleCalendarSyncStatus,
        // Speaking module rebuild (2026-06-11): exam-format bookings + their exam id.
        b.SessionFormat,
        b.ExamSessionId,
        b.CreatedAt,
        // B9: learner projections carry whether LiveKit rooms can run right now.
        liveRoomsAvailable
    };

    private static object MapLearnerBookingDetailResponse(PrivateSpeakingBooking b, bool liveRoomsAvailable) => new
    {
        b.Id,
        b.TutorProfileId,
        tutorName = b.TutorProfile?.DisplayName,
        status = PresentBookingStatus(b.Status),
        b.SessionStartUtc,
        b.DurationMinutes,
        b.TutorTimezone,
        b.LearnerTimezone,
        b.PriceMinorUnits,
        b.Currency,
        b.ProfessionTrack,
        b.PaymentStatus,
        b.PaymentConfirmedAt,
        b.RefundIssued,
        b.RefundAmountMinorUnits,
        b.PenaltyAmountMinorUnits,
        b.EntitlementConsumed,
        b.EntitlementRestoredAt,
        b.EntitlementRestorationReason,
        b.RescheduledFromBookingId,
        b.RescheduledToBookingId,
        b.GoogleCalendarSyncStatus,
        b.GoogleCalendarSyncedAt,
        b.LearnerNotes,
        b.LearnerRating,
        b.LearnerFeedback,
        b.CancelledBy,
        b.CancellationReason,
        b.CancelledAt,
        b.CompletedAt,
        b.CreatedAt,
        liveRoomsAvailable
    };

    private static object MapExpertBookingDetailResponse(PrivateSpeakingBooking b) => new
    {
        b.Id,
        b.TutorProfileId,
        tutorName = b.TutorProfile?.DisplayName,
        status = PresentBookingStatus(b.Status),
        b.SessionStartUtc,
        b.DurationMinutes,
        b.TutorTimezone,
        b.LearnerTimezone,
        b.PriceMinorUnits,
        b.Currency,
        b.ProfessionTrack,
        b.PaymentStatus,
        b.PaymentConfirmedAt,
        b.RefundIssued,
        b.RefundAmountMinorUnits,
        b.PenaltyAmountMinorUnits,
        b.EntitlementConsumed,
        b.EntitlementRestoredAt,
        b.EntitlementRestorationReason,
        b.RescheduledFromBookingId,
        b.RescheduledToBookingId,
        b.GoogleCalendarSyncStatus,
        b.GoogleCalendarSyncedAt,
        b.LearnerNotes,
        b.LearnerRating,
        b.LearnerFeedback,
        b.CancelledBy,
        b.CancellationReason,
        b.CancelledAt,
        b.CompletedAt,
        b.CreatedAt
    };

    private static object MapAdminBookingDetailResponse(PrivateSpeakingBooking b) => new
    {
        b.Id,
        b.LearnerUserId,
        b.TutorProfileId,
        tutorName = b.TutorProfile?.DisplayName,
        status = PresentBookingStatus(b.Status),
        b.SessionStartUtc,
        b.DurationMinutes,
        b.TutorTimezone,
        b.LearnerTimezone,
        b.PriceMinorUnits,
        b.Currency,
        b.ProfessionTrack,
        b.PaymentStatus,
        b.PaymentConfirmedAt,
        b.RefundIssued,
        b.RefundAmountMinorUnits,
        b.PenaltyAmountMinorUnits,
        b.StripeRefundId,
        b.EntitlementSubscriptionId,
        b.EntitlementConsumed,
        b.EntitlementConsumedAt,
        b.EntitlementRestoredAt,
        b.EntitlementRestorationReason,
        b.RescheduledFromBookingId,
        b.RescheduledToBookingId,
        b.GoogleCalendarEventId,
        b.GoogleCalendarSyncStatus,
        b.GoogleCalendarSyncError,
        b.GoogleCalendarSyncedAt,
        b.LearnerNotes,
        b.LearnerRating,
        b.LearnerFeedback,
        b.CancelledBy,
        b.CancellationReason,
        b.CancelledAt,
        b.CompletedAt,
        b.CreatedAt
    };
}

// ── Request DTOs ────────────────────────────────────────────────────────

public record CreatePrivateSpeakingBookingRequest(
    // null / omitted / "any" = "Any available tutor" (server assigns the least-loaded tutor).
    string? TutorProfileId,
    DateTimeOffset SessionStartUtc,
    int DurationMinutes,
    string LearnerTimezone,
    string? LearnerNotes,
    string IdempotencyKey,
    string? ProfessionTrack = null,
    // Speaking module rebuild (2026-06-11): "practice" (default) or "exam".
    string? SessionFormat = null,
    // "paypal" pays the catalog price via embedded PayPal; null/"entitlement" uses a credit.
    string? PaymentMethod = null);

public record CancelBookingRequest(string? Reason);

public record ReschedulePrivateSpeakingBookingRequest(
    DateTimeOffset SessionStartUtc,
    string LearnerTimezone,
    string? LearnerNotes,
    string IdempotencyKey);

public record UpdatePrivateSpeakingConfigRequest(
    bool? IsEnabled,
    int? DefaultPriceMinorUnits,
    string? Currency,
    int? DefaultSlotDurationMinutes,
    int? BufferMinutesBetweenSlots,
    int? MinBookingLeadTimeHours,
    int? MaxBookingAdvanceDays,
    int? CancellationWindowHours,
    bool? AllowReschedule,
    int? RescheduleWindowHours,
    int? ReservationTimeoutMinutes,
    string? ReminderOffsetsHoursJson,
    string? ReminderOffsetsMinutesJson,
    int? RescheduleFreeWindowHours,
    int? RescheduleSameDayPenaltyPercent);

public record CreateTutorProfileRequest(
    string ExpertUserId,
    string DisplayName,
    string Timezone,
    string? Bio,
    int? PriceOverrideMinorUnits,
    int? SlotDurationOverrideMinutes,
    string? SpecialtiesJson);

public record UpdateTutorProfileRequest(
    string? DisplayName,
    string? Bio,
    string? Timezone,
    int? PriceOverrideMinorUnits,
    int? SlotDurationOverrideMinutes,
    string? SpecialtiesJson,
    bool? IsActive);

public record TutorCalibrationOverrideRequest(
    string? Reason,
    DateTimeOffset? ExpiresAt);

public record CreateAvailabilityRuleRequest(
    int DayOfWeek,
    string StartTime,
    string EndTime,
    DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo);

public record UpdateAvailabilityRuleRequest(
    int DayOfWeek,
    string StartTime,
    string EndTime,
    DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive);

public record OverrideRefundRequest(
    int? AmountMinorUnits,
    string? Reason);

public record AdminManualRescheduleRequest(
    DateTimeOffset NewSessionStartUtc,
    string? Reason);

public record AdminEditBookingRequest(
    DateTimeOffset? SessionStartUtc,
    int? DurationMinutes,
    string? ProfessionTrack,
    string? TutorNotes);

public record CreateOverrideRequest(
    DateOnly Date,
    PrivateSpeakingOverrideType OverrideType,
    string? StartTime,
    string? EndTime,
    string? Reason);

file static class PrivateSpeakingHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

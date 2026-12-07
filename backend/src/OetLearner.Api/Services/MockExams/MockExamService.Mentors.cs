using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.MockExams;

public sealed record MockExamMentorUpsertRequest(string? ExpertUserId, string? DisplayName, List<string>? Professions, bool IsActive);
public sealed record MockExamAvailabilityRuleRequest(int DayOfWeek, string? StartTime, string? EndTime, DateOnly? EffectiveFrom, DateOnly? EffectiveTo);
public sealed record MockExamAvailabilityOverrideRequest(DateOnly Date, string? Type, string? StartTime, string? EndTime, string? Reason);
public sealed record MockExamMentorProfessionsRequest(List<string>? Professions);

/// <summary>
/// Real Speaking Mentors (brief section 08). A mentor is an expert account with a private-speaking calendar: weekly
/// hours, extra hours and blocked times live on that calendar, so a mentor who also gives private sessions has one
/// calendar and can never be double-booked. A Centre-only mentor gets an inactive private-speaking profile, which keeps
/// them off the private-session list.
/// </summary>
public sealed partial class MockExamService
{
    private static string? CleanTime(string? value)
        => TimeOnly.TryParseExact((value ?? string.Empty).Trim(), "HH:mm", out var t) ? t.ToString("HH:mm") : null;

    private static string CleanProfessions(List<string>? professions)
        => string.Join(',', (professions ?? [])
            .Select(p => (p ?? string.Empty).Trim().ToLowerInvariant())
            .Where(p => p.Length is > 0 and <= 32 && p.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
            .Distinct()
            .Take(20));

    public async Task<object> AdminMentorsAsync(CancellationToken ct)
    {
        var mentors = await db.MockExamMentors.AsNoTracking().OrderBy(m => m.DisplayName).ToListAsync(ct);
        var expertIds = mentors.Select(m => m.ExpertUserId).ToList();
        var experts = await db.ExpertUsers.AsNoTracking().Where(e => expertIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => new { e.Email, e.Timezone, e.IsActive }, ct);
        var now = DateTimeOffset.UtcNow;
        var upcoming = await db.MockExamBookings.AsNoTracking()
            .Where(b => b.Status == MockExamBookingStatuses.Confirmed && b.StartUtc > now)
            .GroupBy(b => b.MentorId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var candidates = await db.ExpertUsers.AsNoTracking().Where(e => e.IsActive)
            .OrderBy(e => e.DisplayName).Select(e => new { e.Id, e.DisplayName, e.Email }).Take(500).ToListAsync(ct);
        return new
        {
            mentors = mentors.Select(m => new
            {
                id = m.Id,
                expertUserId = m.ExpertUserId,
                tutorProfileId = m.TutorProfileId,
                displayName = m.DisplayName,
                email = experts.TryGetValue(m.ExpertUserId, out var e) ? e.Email : null,
                timezone = e?.Timezone,
                expertActive = e?.IsActive ?? false,
                professions = m.ProfessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries),
                isActive = m.IsActive,
                upcomingBookings = upcoming.TryGetValue(m.Id, out var c) ? c : 0,
            }),
            experts = candidates,
        };
    }

    public async Task<object> AdminUpsertMentorAsync(string adminId, MockExamMentorUpsertRequest request, CancellationToken ct)
    {
        var expert = await db.ExpertUsers.AsNoTracking().FirstOrDefaultAsync(e => e.Id == request.ExpertUserId, ct)
            ?? throw ApiException.NotFound("mock_exam_expert_not_found", "Choose an existing expert (tutor) account.");
        var now = DateTimeOffset.UtcNow;
        var profile = await db.PrivateSpeakingTutorProfiles.FirstOrDefaultAsync(p => p.ExpertUserId == expert.Id, ct);
        if (profile is null)
        {
            profile = new PrivateSpeakingTutorProfile
            {
                Id = NewId("pstp_"),
                ExpertUserId = expert.Id,
                DisplayName = expert.DisplayName,
                Timezone = string.IsNullOrWhiteSpace(expert.Timezone) ? "UTC" : expert.Timezone,
                IsActive = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.PrivateSpeakingTutorProfiles.Add(profile);
        }

        var mentor = await db.MockExamMentors.FirstOrDefaultAsync(m => m.ExpertUserId == expert.Id, ct);
        if (mentor is null)
        {
            mentor = new MockExamMentor { Id = NewId("mem_m_"), ExpertUserId = expert.Id, CreatedAt = now };
            db.MockExamMentors.Add(mentor);
        }
        mentor.TutorProfileId = profile.Id;
        mentor.DisplayName = MockExamLedger.Fit(string.IsNullOrWhiteSpace(request.DisplayName) ? expert.DisplayName : request.DisplayName, 128);
        mentor.ProfessionsCsv = CleanProfessions(request.Professions);
        mentor.IsActive = request.IsActive;
        mentor.UpdatedAt = now;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = now, ActorId = adminId, ActorName = "admin",
            Action = "Mock Exam Mentor Saved", ResourceType = "MockExamMentor", ResourceId = mentor.Id,
            Details = MockExamLedger.Fit($"{mentor.DisplayName}: active={mentor.IsActive}, professions={mentor.ProfessionsCsv}", 2000),
        });
        await db.SaveChangesAsync(ct);
        return new { mentor.Id, mentor.TutorProfileId };
    }

    private async Task<MockExamMentor> MentorByIdAsync(string mentorId, CancellationToken ct)
        => await db.MockExamMentors.FirstOrDefaultAsync(m => m.Id == mentorId, ct)
            ?? throw ApiException.NotFound("mock_exam_mentor_not_found", "Mentor not found.");

    public async Task<MockExamMentor> MentorForExpertAsync(string expertUserId, CancellationToken ct)
        => await db.MockExamMentors.FirstOrDefaultAsync(m => m.ExpertUserId == expertUserId, ct)
            ?? throw ApiException.NotFound("mock_exam_not_a_mentor", "You are not set up as a Mock Speaking mentor. Ask an administrator.");

    public async Task<object> MentorSelfAsync(string expertUserId, CancellationToken ct)
    {
        var mentor = await MentorForExpertAsync(expertUserId, ct);
        return new
        {
            id = mentor.Id,
            displayName = mentor.DisplayName,
            isActive = mentor.IsActive,
            professions = mentor.ProfessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries),
            availability = await AvailabilityAsync(mentor.Id, ct),
        };
    }

    public async Task<object> MentorSetProfessionsAsync(string expertUserId, MockExamMentorProfessionsRequest request, CancellationToken ct)
    {
        var mentor = await MentorForExpertAsync(expertUserId, ct);
        mentor.ProfessionsCsv = CleanProfessions(request.Professions);
        mentor.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return await MentorSelfAsync(expertUserId, ct);
    }

    public async Task<object> AvailabilityAsync(string mentorId, CancellationToken ct)
    {
        var mentor = await MentorByIdAsync(mentorId, ct);
        var profile = await db.PrivateSpeakingTutorProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == mentor.TutorProfileId, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var rules = await db.PrivateSpeakingAvailabilityRules.AsNoTracking()
            .Where(r => r.TutorProfileId == mentor.TutorProfileId && r.IsActive)
            .OrderBy(r => r.DayOfWeek).ThenBy(r => r.StartTime).ToListAsync(ct);
        var overrides = await db.PrivateSpeakingAvailabilityOverrides.AsNoTracking()
            .Where(o => o.TutorProfileId == mentor.TutorProfileId && o.Date >= today)
            .OrderBy(o => o.Date).ThenBy(o => o.StartTime).ToListAsync(ct);
        return new
        {
            mentorId = mentor.Id,
            timezone = profile?.Timezone ?? "UTC",
            sharedWithPrivateSpeaking = profile?.IsActive ?? false,
            rules = rules.Select(r => new { r.Id, r.DayOfWeek, r.StartTime, r.EndTime, r.EffectiveFrom, r.EffectiveTo }),
            overrides = overrides.Select(o => new { o.Id, o.Date, type = o.OverrideType == PrivateSpeakingOverrideType.Blocked ? "blocked" : "extra", o.StartTime, o.EndTime, o.Reason }),
        };
    }

    public async Task<object> SetMentorTimezoneAsync(string mentorId, string? timezone, CancellationToken ct)
    {
        var mentor = await MentorByIdAsync(mentorId, ct);
        var tz = NormalizeTimezone(timezone) ?? throw ApiException.Validation("mock_exam_timezone", "Choose a valid time zone.");
        var profile = await db.PrivateSpeakingTutorProfiles.FirstAsync(p => p.Id == mentor.TutorProfileId, ct);
        profile.Timezone = tz;
        profile.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return await AvailabilityAsync(mentorId, ct);
    }

    public async Task<object> AddAvailabilityRuleAsync(string mentorId, MockExamAvailabilityRuleRequest request, CancellationToken ct)
    {
        var mentor = await MentorByIdAsync(mentorId, ct);
        var start = CleanTime(request.StartTime);
        var end = CleanTime(request.EndTime);
        if (request.DayOfWeek is < 0 or > 6 || start is null || end is null || string.CompareOrdinal(end, start) <= 0)
            throw ApiException.Validation("mock_exam_availability_invalid", "Give a day and a start time before the end time (HH:mm).");
        if (request.EffectiveFrom is { } from && request.EffectiveTo is { } to && to < from)
            throw ApiException.Validation("mock_exam_availability_dates", "The end date is before the start date.");
        db.PrivateSpeakingAvailabilityRules.Add(new PrivateSpeakingAvailabilityRule
        {
            Id = NewId("psar_"),
            TutorProfileId = mentor.TutorProfileId,
            DayOfWeek = request.DayOfWeek,
            StartTime = start,
            EndTime = end,
            IsActive = true,
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
        });
        await db.SaveChangesAsync(ct);
        return await AvailabilityAsync(mentorId, ct);
    }

    public async Task<object> DeleteAvailabilityRuleAsync(string mentorId, string ruleId, CancellationToken ct)
    {
        var mentor = await MentorByIdAsync(mentorId, ct);
        var rule = await db.PrivateSpeakingAvailabilityRules.FirstOrDefaultAsync(r => r.Id == ruleId && r.TutorProfileId == mentor.TutorProfileId, ct)
            ?? throw ApiException.NotFound("mock_exam_rule_not_found", "Not found.");
        // Booked appointments stay booked; removing hours only stops new bookings.
        db.PrivateSpeakingAvailabilityRules.Remove(rule);
        await db.SaveChangesAsync(ct);
        return await AvailabilityAsync(mentorId, ct);
    }

    public async Task<object> AddAvailabilityOverrideAsync(string mentorId, MockExamAvailabilityOverrideRequest request, CancellationToken ct)
    {
        var mentor = await MentorByIdAsync(mentorId, ct);
        var type = (request.Type ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "blocked" => PrivateSpeakingOverrideType.Blocked,
            "extra" => PrivateSpeakingOverrideType.ExtraAvailability,
            _ => throw ApiException.Validation("mock_exam_override_type", "Choose blocked or extra."),
        };
        var start = string.IsNullOrWhiteSpace(request.StartTime) ? null : CleanTime(request.StartTime);
        var end = string.IsNullOrWhiteSpace(request.EndTime) ? null : CleanTime(request.EndTime);
        var wholeDay = start is null && end is null;
        if (!wholeDay && (start is null || end is null || string.CompareOrdinal(end, start) <= 0))
            throw ApiException.Validation("mock_exam_override_time", "Give a start time before the end time (HH:mm), or leave both empty for the whole day.");
        if (type == PrivateSpeakingOverrideType.ExtraAvailability && wholeDay)
            throw ApiException.Validation("mock_exam_override_time", "Extra hours need a start and end time.");
        if (request.Date < DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)))
            throw ApiException.Validation("mock_exam_override_past", "Choose today or a later date.");
        db.PrivateSpeakingAvailabilityOverrides.Add(new PrivateSpeakingAvailabilityOverride
        {
            Id = NewId("psao_"),
            TutorProfileId = mentor.TutorProfileId,
            Date = request.Date,
            OverrideType = type,
            StartTime = start,
            EndTime = end,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : MockExamLedger.Fit(request.Reason, 200),
        });
        await db.SaveChangesAsync(ct);
        return await AvailabilityAsync(mentorId, ct);
    }

    public async Task<object> DeleteAvailabilityOverrideAsync(string mentorId, string overrideId, CancellationToken ct)
    {
        var mentor = await MentorByIdAsync(mentorId, ct);
        var row = await db.PrivateSpeakingAvailabilityOverrides.FirstOrDefaultAsync(o => o.Id == overrideId && o.TutorProfileId == mentor.TutorProfileId, ct)
            ?? throw ApiException.NotFound("mock_exam_override_not_found", "Not found.");
        db.PrivateSpeakingAvailabilityOverrides.Remove(row);
        await db.SaveChangesAsync(ct);
        return await AvailabilityAsync(mentorId, ct);
    }

    /// <summary>Admin calendar view: the free slots of every active mentor for the next days, plus booked appointments.</summary>
    public async Task<object> AdminCalendarAsync(string? profession, int days, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var to = now.AddDays(Math.Clamp(days, 1, 60));
        var bookings = await db.MockExamBookings.AsNoTracking()
            .Where(b => b.StartUtc >= now.AddDays(-1) && b.StartUtc <= to)
            .OrderBy(b => b.StartUtc)
            .Select(b => new { b.Id, b.SittingId, b.MentorId, b.StartUtc, b.EndUtc, b.Status, b.ZoomStatus })
            .ToListAsync(ct);
        object? slots = null;
        if (!string.IsNullOrWhiteSpace(profession))
        {
            slots = (await MentorSlotsAsync(profession.Trim().ToLowerInvariant(), now, to, null, null, ct))
                .Select(s => new { mentorId = s.MentorId, mentor = s.MentorName, startUtc = s.StartUtc, endUtc = s.EndUtc });
        }
        return new { serverNow = now, bookings, slots };
    }
}

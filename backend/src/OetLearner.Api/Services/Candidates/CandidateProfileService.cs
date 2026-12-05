using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Candidates;

public sealed record WelcomeRequest(string? ProfessionId, string? ExamBookingStatus, DateOnly? ExamDate, string? ExamFormat);

public sealed record ContactDetailsRequest(
    string? FirstName,
    string? LastName,
    string? MobileNumber,
    string? MobileCountryIso,
    string? ExamBookingStatus,
    DateOnly? ExamDate,
    string? ExamFormat,
    bool? MarketingEmailOptIn,
    bool? MarketingWhatsAppOptIn);

public sealed record PresenceBeatRequest(string? SessionId, bool Interacted, bool Practising);

/// <summary>
/// The candidate's own Welcome answers and contact details (owner brief 6 Nov 2026). The profession and exam date and format are saved
/// to the fields the rest of the platform already reads (<see cref="LearnerUser.ActiveProfessionId"/>, <see cref="LearnerGoal"/>), never to a copy.
/// </summary>
public sealed class CandidateProfileService(LearnerDbContext db, LearnerService learners, TimeProvider clock)
{
    /// <summary>The twelve OET professions, in the order the Welcome shows them. Academic English in the signup catalogue is not one.</summary>
    public static readonly IReadOnlyList<string> OetProfessionIds =
    [
        "medicine", "nursing", "dentistry", "pharmacy", "physiotherapy", "dietetics",
        "occupational-therapy", "optometry", "podiatry", "radiography", "speech-pathology", "veterinary",
    ];

    private static readonly string[] BookingStatuses = ["booked", "not_booked", "not_sure"];

    public async Task CompleteWelcomeAsync(string userId, WelcomeRequest request, CancellationToken ct)
    {
        var professionId = (request.ProfessionId ?? string.Empty).Trim().ToLowerInvariant();
        if (!OetProfessionIds.Contains(professionId, StringComparer.Ordinal)
            || !await db.SignupProfessionCatalog.AsNoTracking().AnyAsync(p => p.Id == professionId && p.IsActive, ct))
        {
            throw ApiException.Validation(
                "profession_invalid",
                "Select your profession.",
                [new ApiFieldError("professionId", "invalid", "Select your profession.")]);
        }

        var profile = await db.LearnerRegistrationProfiles.FirstOrDefaultAsync(p => p.LearnerUserId == userId, ct)
            ?? throw ApiException.NotFound("registration_profile_missing", "This account has no registration details.");
        var (status, examDate, examFormat) = NormalizeBooking(request.ExamBookingStatus, request.ExamDate, request.ExamFormat);

        // The registered profession is set BEFORE the goal is saved so the goals path judges the exam format (Paper-Based is
        // Medicine and Nursing only) against the profession the candidate is choosing now, not the one they had before.
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        user.ActiveProfessionId = professionId;

        await SaveGoalAsync(userId, professionId, examDate, examFormat, ct);

        var now = clock.GetUtcNow();
        profile.ProfessionId = professionId;
        profile.ExamTypeId ??= "oet";
        profile.ExamBookingStatus = status;
        profile.TargetExamDate = examDate ?? profile.TargetExamDate;
        profile.WelcomeCompletedAt ??= now;
        profile.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    public async Task DismissWelcomeAsync(string userId, CancellationToken ct)
    {
        var profile = await db.LearnerRegistrationProfiles.FirstOrDefaultAsync(p => p.LearnerUserId == userId, ct);
        if (profile is null || profile.WelcomeCompletedAt is not null || profile.WelcomeDismissedAt is not null) return;
        profile.WelcomeDismissedAt = clock.GetUtcNow();
        profile.UpdatedAt = profile.WelcomeDismissedAt.Value;
        await db.SaveChangesAsync(ct);
    }

    public async Task<object> GetContactDetailsAsync(string userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        var profile = await db.LearnerRegistrationProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.LearnerUserId == userId, ct);
        var goal = await db.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .OrderByDescending(g => g.TargetExamDateSetByUser)
            .Select(g => new { g.TargetExamDate, g.TargetExamDateSetByUser, g.TargetExamMode })
            .FirstOrDefaultAsync(ct);

        return new
        {
            firstName = profile?.FirstName,
            lastName = profile?.LastName,
            email = user.Email,
            mobileNumber = profile?.MobileE164 ?? profile?.MobileNumber,
            mobileCountryIso = profile?.MobileCountryIso,
            examBookingStatus = profile?.ExamBookingStatus,
            examDate = goal is { TargetExamDateSetByUser: true } ? goal.TargetExamDate : null,
            examFormat = goal?.TargetExamMode,
            marketingEmailOptIn = profile?.MarketingEmailOptIn ?? false,
            marketingWhatsAppOptIn = profile?.MarketingWhatsAppOptIn ?? false,
            marketingConsentAt = profile?.MarketingConsentAt,
            registrationMethod = profile?.RegistrationMethod,
        };
    }

    public async Task SaveContactDetailsAsync(string userId, ContactDetailsRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        var now = clock.GetUtcNow();
        var profile = await db.LearnerRegistrationProfiles.FirstOrDefaultAsync(p => p.LearnerUserId == userId, ct);
        if (profile is null)
        {
            // An account from before signup profiles existed (imported or admin-created) can still correct its own details.
            if (string.IsNullOrWhiteSpace(user.AuthAccountId))
            {
                throw ApiException.NotFound("registration_profile_missing", "This account has no registration details.");
            }

            profile = new LearnerRegistrationProfile
            {
                Id = $"signup_{Guid.NewGuid():N}",
                ApplicationUserAccountId = user.AuthAccountId,
                LearnerUserId = userId,
                FirstName = user.DisplayName,
                LastName = string.Empty,
                SessionId = string.Empty,
                MobileNumber = string.Empty,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.LearnerRegistrationProfiles.Add(profile);
        }

        if (request.FirstName is not null)
        {
            var first = request.FirstName.Trim();
            if (first.Length == 0)
            {
                throw ApiException.Validation("first_name_required", "First name is required.");
            }
            profile.FirstName = first.Length <= 128 ? first : first[..128];
        }
        if (request.LastName is not null)
        {
            var last = request.LastName.Trim();
            profile.LastName = last.Length <= 128 ? last : last[..128];
        }

        if (request.MobileNumber is not null)
        {
            var parsed = PhoneNumberPolicy.TryParse(request.MobileNumber, request.MobileCountryIso)
                ?? throw ApiException.Validation(
                    "mobile_number_invalid",
                    "Enter a valid mobile number for the selected country.",
                    [new ApiFieldError("mobileNumber", "invalid", "Enter a valid mobile number for the selected country.")]);
            profile.MobileNumber = parsed.E164;
            profile.MobileE164 = parsed.E164;
            profile.MobileCountryIso = parsed.CountryIso;
        }

        if (request.ExamBookingStatus is not null)
        {
            var (status, examDate, examFormat) = NormalizeBooking(request.ExamBookingStatus, request.ExamDate, request.ExamFormat);
            profile.ExamBookingStatus = status;
            if (status == "booked")
            {
                await SaveGoalAsync(userId, null, examDate, examFormat, ct);
            }
        }

        var consentChanged = false;
        if (request.MarketingEmailOptIn is { } email && email != profile.MarketingEmailOptIn)
        {
            profile.MarketingEmailOptIn = email;
            consentChanged = true;
        }
        if (request.MarketingWhatsAppOptIn is { } whatsApp && whatsApp != profile.MarketingWhatsAppOptIn)
        {
            profile.MarketingWhatsAppOptIn = whatsApp;
            consentChanged = true;
        }
        if (consentChanged)
        {
            profile.MarketingConsentAt = now;
            profile.MarketingConsentSource = "settings";
        }

        profile.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    private async Task SaveGoalAsync(string userId, string? professionId, DateOnly? examDate, string? examFormat, CancellationToken ct)
    {
        // Through the goals path on purpose: it validates the exam format and tops up a bundle buyer's Listening and Reading exams.
        await learners.PatchGoalsAsync(
            userId,
            new PatchGoalsRequest(
                ProfessionId: professionId,
                TargetExamDate: examDate,
                OverallGoal: null,
                ExamFamilyCode: null,
                TargetWritingScore: null,
                TargetSpeakingScore: null,
                TargetReadingScore: null,
                TargetListeningScore: null,
                PreviousAttempts: null,
                WeakSubtests: null,
                StudyHoursPerWeek: null,
                TargetCountry: null,
                TargetOrganization: null,
                DraftState: null,
                TargetExamMode: examFormat),
            ct);
    }

    private (string Status, DateOnly? ExamDate, string? ExamFormat) NormalizeBooking(string? status, DateOnly? examDate, string? examFormat)
    {
        var normalized = (status ?? string.Empty).Trim().ToLowerInvariant();
        if (!BookingStatuses.Contains(normalized, StringComparer.Ordinal))
        {
            throw ApiException.Validation(
                "exam_booking_status_invalid",
                "Tell us whether you have booked your OET exam.",
                [new ApiFieldError("examBookingStatus", "invalid", "Choose one of the three answers.")]);
        }

        // Only a booked exam has a date and a format. A date sent with any other answer is ignored, never stored.
        if (normalized != "booked") return (normalized, null, null);

        if (examDate is null)
        {
            throw ApiException.Validation(
                "exam_date_required",
                "Choose the date of your booked exam.",
                [new ApiFieldError("examDate", "required", "Choose the date of your booked exam.")]);
        }
        if (examDate < DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime))
        {
            throw ApiException.Validation(
                "exam_date_in_past",
                "Your exam date must be today or later.",
                [new ApiFieldError("examDate", "past", "Your exam date must be today or later.")]);
        }

        return (normalized, examDate, string.IsNullOrWhiteSpace(examFormat) ? null : examFormat.Trim().ToLowerInvariant());
    }
}

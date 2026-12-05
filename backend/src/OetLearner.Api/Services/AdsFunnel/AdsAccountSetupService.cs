using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Candidates;

namespace OetLearner.Api.Services.AdsFunnel;

public sealed record AdsAccountSetupRequest(
    string? FirstName,
    string? LastName,
    string? MobileNumber,
    string? MobileCountryIso,
    string? Password,
    string? ExamBookingStatus,
    DateOnly? ExamDate,
    string? ExamFormat,
    string? ProfessionId,
    bool? AgreeToTerms,
    bool? AgreeToPrivacy,
    bool? MarketingEmailOptIn,
    bool? MarketingWhatsAppOptIn);

/// <summary>
/// "Complete my registration" for an account the ads checkout created (docs/ADS-FUNNEL-2026-12-01.md section 7.9). It asks for
/// the fields a normal signup asks (password under the existing policy, mobile, consents, exam details, profession), saves them
/// through the same services the Welcome and contact-details pages use, clears <c>AccountSetupPending</c>, and then activates
/// every order that was held for it, exactly once.
/// </summary>
public sealed class AdsAccountSetupService(
    LearnerDbContext db,
    CandidateProfileService profiles,
    LearnerService learners,
    PasswordPolicyService passwordPolicy,
    IPasswordHasher<ApplicationUserAccount> passwordHasher,
    TimeProvider clock)
{
    private static readonly string[] ExamFormats = ["computer", "paper", "home", "unsure"];

    public async Task<object> GetAsync(string userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw ApiException.NotFound("learner_not_found", "No learner profile found for this account.");
        var profile = await db.LearnerRegistrationProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.LearnerUserId == userId, ct);
        var goalMode = await db.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => g.TargetExamMode)
            .FirstOrDefaultAsync(ct);
        var pending = profile?.AccountSetupPending ?? false;

        // What the visitor chose on the ads page (profession may be "other-allied-health", which is not a single profession id).
        string? chosenProfession = null;
        string? chosenFormat = null;
        if (pending && !string.IsNullOrWhiteSpace(user.Email))
        {
            var normalized = user.Email.Trim().ToUpperInvariant();
            var contextJson = await db.GuestCheckoutChallenges.AsNoTracking()
                .Where(c => c.EmailNormalized == normalized && c.ConsumedAt != null)
                .OrderByDescending(c => c.ConsumedAt)
                .Select(c => c.ContextJson)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(contextJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(contextJson);
                    chosenProfession = doc.RootElement.TryGetProperty("ProfessionId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    chosenFormat = doc.RootElement.TryGetProperty("ExamFormat", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                }
                catch (JsonException)
                {
                    // A malformed context only loses the prefill.
                }
            }
        }

        var heldOrders = await db.BillingQuotes.AsNoTracking()
            .CountAsync(q => q.UserId == userId && q.ActivationHeldForSetup && q.Status != BillingQuoteStatus.Completed, ct);

        var professionId = profile?.ProfessionId ?? user.ActiveProfessionId ?? chosenProfession;
        var examFormat = goalMode ?? chosenFormat;
        // Product rule 5 Dec 2026: a registration still in setup never pre-selects Paper-Based for a profession that is not offered it
        // (an older saved ads choice). Display only: nothing stored is rewritten, and a completed account is reported as it is.
        if (pending
            && OetLearner.Api.Services.Entitlements.ExamFormatPolicy.IsPaper(examFormat)
            && !OetLearner.Api.Services.Entitlements.ExamFormatPolicy.IsPaperEligible(professionId))
        {
            examFormat = OetLearner.Api.Services.Entitlements.ExamFormatPolicy.Computer;
        }

        return new
        {
            pending,
            firstName = profile?.FirstName,
            lastName = profile?.LastName,
            email = user.Email,
            professionId,
            examFormat,
            // A setup-pending account was created without a password anyone knows.
            hasPassword = !pending,
            heldOrders,
        };
    }

    public async Task<object> CompleteAsync(string userId, AdsAccountSetupRequest request, CancellationToken ct)
    {
        var profile = await db.LearnerRegistrationProfiles.FirstOrDefaultAsync(p => p.LearnerUserId == userId, ct);
        if (profile is not { AccountSetupPending: true })
        {
            throw ApiException.Conflict("account_setup_not_pending", "Your registration is already complete.");
        }

        var account = await db.ApplicationUserAccounts.FirstAsync(a => a.Id == profile.ApplicationUserAccountId, ct);

        // Validate everything before anything is written.
        var firstName = (request.FirstName ?? string.Empty).Trim();
        if (firstName.Length == 0)
        {
            throw ApiException.Validation("first_name_required", "First name is required.",
                [new ApiFieldError("firstName", "required", "First name is required.")]);
        }
        if (request.AgreeToTerms is not true)
        {
            throw ApiException.Validation("terms_required", "Accept the terms to continue.",
                [new ApiFieldError("agreeToTerms", "required", "Accept the terms to continue.")]);
        }
        if (request.AgreeToPrivacy is not true)
        {
            throw ApiException.Validation("privacy_required", "Accept the privacy policy to continue.",
                [new ApiFieldError("agreeToPrivacy", "required", "Accept the privacy policy to continue.")]);
        }
        if (PhoneNumberPolicy.TryParse((request.MobileNumber ?? string.Empty).Trim(), request.MobileCountryIso) is null)
        {
            throw ApiException.Validation("mobile_number_invalid", "Enter a valid mobile number for the selected country.",
                [new ApiFieldError("mobileNumber", "invalid", "Enter a valid mobile number for the selected country.")]);
        }
        if (string.IsNullOrEmpty(request.Password))
        {
            throw ApiException.Validation("password_required", "Password is required.",
                [new ApiFieldError("password", "required", "Password is required.")]);
        }
        await passwordPolicy.EnsurePasswordAcceptableAsync(request.Password, account.Email, ct);
        var examFormat = (request.ExamFormat ?? string.Empty).Trim().ToLowerInvariant();
        if (examFormat.Length > 0 && !ExamFormats.Contains(examFormat, StringComparer.Ordinal))
        {
            throw ApiException.Validation("exam_format_invalid", "Choose your exam format.",
                [new ApiFieldError("examFormat", "invalid", "Choose your exam format.")]);
        }
        // Product rule 5 Dec 2026: refused up front (before anything is saved) so a refused request leaves the registration as it was.
        if (OetLearner.Api.Services.Entitlements.ExamFormatPolicy.IsPaper(examFormat)
            && !OetLearner.Api.Services.Entitlements.ExamFormatPolicy.IsPaperEligible(request.ProfessionId))
        {
            throw OetLearner.Api.Services.Entitlements.ExamFormatPolicy.PaperNotAvailable();
        }

        // Profession, exam booking (date and format when booked) and WelcomeCompletedAt: the Welcome's own save path.
        await profiles.CompleteWelcomeAsync(userId, new WelcomeRequest(request.ProfessionId, request.ExamBookingStatus, request.ExamDate, examFormat), ct);
        // Names and mobile: the contact-details save path (it validates and normalises the number).
        await profiles.SaveContactDetailsAsync(userId, new ContactDetailsRequest(
            request.FirstName, request.LastName, request.MobileNumber, request.MobileCountryIso,
            ExamBookingStatus: null, ExamDate: null, ExamFormat: null,
            MarketingEmailOptIn: null, MarketingWhatsAppOptIn: null), ct);
        // A format chosen without a booked exam is still the learner's target format.
        if (examFormat.Length > 0 && !string.Equals(request.ExamBookingStatus?.Trim(), "booked", StringComparison.OrdinalIgnoreCase))
        {
            await learners.PatchGoalsAsync(userId, new PatchGoalsRequest(
                ProfessionId: null, TargetExamDate: null, OverallGoal: null, ExamFamilyCode: null,
                TargetWritingScore: null, TargetSpeakingScore: null, TargetReadingScore: null, TargetListeningScore: null,
                PreviousAttempts: null, WeakSubtests: null, StudyHoursPerWeek: null, TargetCountry: null,
                TargetOrganization: null, DraftState: null, TargetExamMode: examFormat), ct);
        }

        var now = clock.GetUtcNow();
        account.PasswordHash = passwordHasher.HashPassword(account, request.Password);
        account.UpdatedAt = now;

        var marketingEmail = request.MarketingEmailOptIn ?? false;
        var marketingWhatsApp = request.MarketingWhatsAppOptIn ?? false;
        profile.AgreeToTerms = true;
        profile.AgreeToPrivacy = true;
        profile.MarketingEmailOptIn = marketingEmail;
        profile.MarketingWhatsAppOptIn = marketingWhatsApp;
        profile.MarketingOptIn = marketingEmail || marketingWhatsApp;
        profile.MarketingConsentAt = marketingEmail || marketingWhatsApp ? now : null;
        profile.MarketingConsentSource = marketingEmail || marketingWhatsApp ? "signup:ads_checkout" : null;
        profile.AccountSetupPending = false;
        profile.WelcomeCompletedAt ??= now;
        profile.UpdatedAt = now;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = userId,
            ActorAuthAccountId = account.Id,
            ActorName = "learner",
            Action = "ads_checkout.registration_completed",
            ResourceType = "LearnerRegistrationProfile",
            ResourceId = profile.Id,
            Details = JsonSerializer.Serialize(new { marketingEmail, marketingWhatsApp }),
        });
        // Exactly one completion wins (a double click or two tabs): only the request that flips the flag goes on to activate
        // the held orders, so they can never be released twice in parallel.
        var claimed = await db.LearnerRegistrationProfiles
            .Where(p => p.Id == profile.Id && p.AccountSetupPending)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AccountSetupPending, false), ct);
        if (claimed == 0)
        {
            throw ApiException.Conflict("account_setup_not_pending", "Your registration is already complete.");
        }
        await db.SaveChangesAsync(ct);

        // Both conditions now hold for every order that waited: activate each one exactly once.
        var activatedOrders = await learners.ActivateHeldOrdersAsync(userId, ct);
        return new { completed = true, activatedOrders };
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Candidates;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AdsFunnel;

public sealed record AdsCheckoutContext(
    string? ProfessionId,
    string? ExamFormat,
    string? ProductCode,
    string? ProductKind,
    string? Country,
    string? DisplayCurrency,
    Dictionary<string, string?>? Attribution);

public sealed record AdsSendCodeRequest(string? FullName, string? Email, string? FormToken, string? Website, AdsCheckoutContext? Context);

public sealed record AdsResendCodeRequest(string? ChallengeId);

public sealed record AdsVerifyCodeRequest(string? ChallengeId, string? Code);

public sealed record AdsResumeSessionRequest(string? Token);

public sealed record AdsCodeChallengeResponse(string ChallengeId, string DestinationHint, DateTimeOffset ExpiresAt, int RetryAfterSeconds);

/// <summary>
/// The ads checkout "full name + verified email" step (docs/ADS-FUNNEL-2026-12-01.md sections 0 and 7.2-7.5, 7.10). A 6-digit
/// email code proves the mailbox; the server then creates (or reuses) the learner account for that email and issues a normal
/// session, so the existing authenticated checkout runs unchanged. The reply to "send code" never reveals whether an account
/// exists, the code is stored only as a SHA-256 hash, compared in constant time and used once.
/// </summary>
public sealed class AdsCheckoutService(
    LearnerDbContext db,
    AuthService auth,
    LearnerService learners,
    IEmailSender emailSender,
    IPasswordHasher<ApplicationUserAccount> passwordHasher,
    IDataProtectionProvider dataProtection,
    IAdsResumeLinkService resumeLinks,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider clock,
    ILogger<AdsCheckoutService> logger)
{
    private const string ExamFormatComputer = "computer";
    private const string ExamFormatPaper = "paper";

    private ITimeLimitedDataProtector FormProtector => dataProtection.CreateProtector("AdsFunnel.CheckoutForm.v1").ToTimeLimitedDataProtector();

    private static TimeSpan CodeLifetime => TimeSpan.FromMinutes(Tunables.AdsCodeLifetimeMinutes.Value);
    private static int ResendCooldownSeconds => Tunables.AdsCodeResendCooldownSeconds.Value;

    public string NewFormToken()
    {
        EnsureEnabled();
        return FormProtector.Protect(clock.GetUtcNow().UtcTicks.ToString(CultureInfo.InvariantCulture), TimeSpan.FromDays(2));
    }

    public async Task<AdsCodeChallengeResponse> SendCodeAsync(AdsSendCodeRequest request, CancellationToken ct)
    {
        EnsureEnabled();
        CheckHuman(request.FormToken, request.Website);

        var fullName = string.Join(' ', (request.FullName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (fullName.Length is < 2 or > 200)
        {
            throw ApiException.Validation("invalid_name", "Enter your full name.",
                [new ApiFieldError("fullName", "invalid", "Enter your full name.")]);
        }

        string email;
        try
        {
            email = AuthEmailAddress.TrimAndValidateOrThrow(request.Email ?? string.Empty);
        }
        catch (ApiException)
        {
            throw ApiException.Validation("invalid_email", "Enter a valid email address.",
                [new ApiFieldError("email", "invalid", "Enter a valid email address.")]);
        }

        var normalized = email.ToUpperInvariant();
        var now = clock.GetUtcNow();
        var cooldownStart = now.AddSeconds(-ResendCooldownSeconds);
        var recent = await db.GuestCheckoutChallenges.AsNoTracking()
            .Where(c => c.EmailNormalized == normalized && c.LastSentAt != null && c.LastSentAt > cooldownStart)
            .OrderByDescending(c => c.LastSentAt)
            .Select(c => c.LastSentAt)
            .FirstOrDefaultAsync(ct);
        if (recent is { } lastSent)
        {
            throw Cooldown(lastSent, now);
        }

        var challenge = new GuestCheckoutChallenge
        {
            Id = Guid.NewGuid().ToString("N"),
            EmailNormalized = normalized,
            Email = email,
            FullName = fullName,
            CodeHash = string.Empty,
            CreatedAt = now,
            ExpiresAt = now.Add(CodeLifetime),
            IpHash = HashIp(),
            ContextJson = SerializeContext(request.Context),
        };
        db.GuestCheckoutChallenges.Add(challenge);
        await IssueAndSendAsync(challenge, now, ct);
        return ToResponse(challenge);
    }

    public async Task<AdsCodeChallengeResponse> ResendCodeAsync(AdsResendCodeRequest request, CancellationToken ct)
    {
        EnsureEnabled();
        var challenge = await FindOpenChallengeAsync(request.ChallengeId, ct)
            ?? throw ApiException.NotFound("challenge_not_found", "This code request has expired. Please start again.");
        var now = clock.GetUtcNow();
        // The wait applies per email address, across every open checkout attempt for it (not only this one), so parallel
        // attempts cannot multiply the code emails or the guesses.
        var cooldownStart = now.AddSeconds(-ResendCooldownSeconds);
        var recent = await db.GuestCheckoutChallenges.AsNoTracking()
            .Where(c => c.EmailNormalized == challenge.EmailNormalized && c.LastSentAt != null && c.LastSentAt > cooldownStart)
            .OrderByDescending(c => c.LastSentAt)
            .Select(c => c.LastSentAt)
            .FirstOrDefaultAsync(ct);
        if (recent is { } lastSent)
        {
            throw Cooldown(lastSent, now);
        }
        if (challenge.SendCount >= Tunables.AdsCodeMaxSends.Value)
        {
            throw ApiException.TooManyRequests("otp_send_limit", "Too many codes were requested. Please start again.");
        }

        challenge.ExpiresAt = now.Add(CodeLifetime);
        challenge.AttemptCount = 0;
        await IssueAndSendAsync(challenge, now, ct);
        return ToResponse(challenge);
    }

    public async Task<object> VerifyAsync(AdsVerifyCodeRequest request, CancellationToken ct)
    {
        EnsureEnabled();
        var invalid = ApiException.Validation("invalid_otp_code", "The verification code is invalid.");
        var challenge = await FindOpenChallengeAsync(request.ChallengeId, ct) ?? throw invalid;
        var now = clock.GetUtcNow();
        if (challenge.ExpiresAt <= now)
        {
            throw ApiException.Validation("expired_otp_code", "The verification code has expired.");
        }
        // Reserve one attempt atomically BEFORE comparing, so parallel guesses cannot all pass a stale in-memory count.
        var maxAttempts = Tunables.AdsCodeMaxAttempts.Value;
        var reserved = await db.GuestCheckoutChallenges
            .Where(c => c.Id == challenge.Id && c.ConsumedAt == null && c.AttemptCount < maxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.AttemptCount, c => c.AttemptCount + 1), ct);
        if (reserved == 0)
        {
            throw ApiException.Validation("otp_attempts_exceeded", "Too many invalid attempts. Request a new code.");
        }

        var presented = Encoding.ASCII.GetBytes(HashOfCode(challenge.Id, challenge.EmailNormalized, VerificationCodeDigits.Normalize(request.Code)));
        var stored = Encoding.ASCII.GetBytes(challenge.CodeHash);
        if (!CryptographicOperations.FixedTimeEquals(presented, stored))
        {
            throw invalid;
        }

        // Single use, even under two concurrent correct submissions.
        var claimed = await db.GuestCheckoutChallenges
            .Where(c => c.Id == challenge.Id && c.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, (DateTimeOffset?)now).SetProperty(c => c.VerifiedAt, (DateTimeOffset?)now), ct);
        if (claimed == 0) throw invalid;

        var context = ReadContext(challenge.ContextJson);
        var account = await db.ApplicationUserAccounts.FirstOrDefaultAsync(a => a.NormalizedEmail == challenge.EmailNormalized, ct);
        string accountState;
        if (account is null)
        {
            account = await CreateQuietAccountAsync(challenge, context, now, ct);
            accountState = "new";
        }
        else
        {
            accountState = "existing";
            if (!await CanSignInByCodeAsync(account, now, ct))
            {
                return new { status = "requires_sign_in", email = challenge.Email };
            }
        }

        // A password-less (setup-pending) account has nothing but the mailbox guarding it, so the code just confirmed is also
        // its device approval; an account with a password still goes through the normal device check (and sign-in).
        var setupPending = await db.LearnerRegistrationProfiles.AsNoTracking()
            .AnyAsync(p => p.ApplicationUserAccountId == account.Id && p.AccountSetupPending, ct);
        AuthSessionResponse session;
        try
        {
            session = await auth.CompleteDirectSignInAsync(account.Id, markEmailVerified: true, ct, mailboxProven: setupPending);
        }
        catch (Exception ex) when (ex is DeviceVerificationRequiredException or DeviceChangeCooldownException or MfaChallengeRequiredException or ApiException)
        {
            // The normal sign-in (with its own device / risk checks) takes over; nothing here reveals why.
            logger.LogInformation("Ads checkout code verified for {AccountState} account but a direct session was refused: {Reason}.", accountState, ex.GetType().Name);
            return new { status = "requires_sign_in", email = challenge.Email };
        }

        var learnerId = session.CurrentUser.UserId;
        if (setupPending)
        {
            session = session with { CurrentUser = session.CurrentUser with { AccountSetupPending = true } };
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = learnerId,
            ActorAuthAccountId = account.Id,
            ActorName = "ads_checkout",
            Action = "ads_checkout.verified",
            ResourceType = "GuestCheckoutChallenge",
            ResourceId = challenge.Id,
            Details = JsonSerializer.Serialize(new { accountState, setupPending, productCode = context.ProductCode }),
        });
        await db.SaveChangesAsync(ct);

        return new { status = "signed_in", accountState, session };
    }

    /// <summary>
    /// POST /v1/public/ads/resume-session: a valid email link token opens a session only while the account is still a learner in
    /// setup without MFA. Anything else answers <c>sign_in_required</c>, so the link then just opens the page.
    /// </summary>
    public async Task<object> ResumeSessionAsync(AdsResumeSessionRequest request, CancellationToken ct)
    {
        var signInRequired = new { status = "sign_in_required" };
        if (resumeLinks.ReadToken(request.Token) is not { } ids) return signInRequired;

        var account = await db.ApplicationUserAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == ids.AccountId, ct);
        var now = clock.GetUtcNow();
        if (account is null
            || account.DeletedAt is not null
            || account.AuthenticatorEnabledAt is not null
            || (account.LockoutUntil is { } lockout && lockout > now)
            || !string.Equals(account.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal)
            // A password set since the link was sent (Forgot Password) retires the link.
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(AdsResumeLinkService.PasswordStampOf(account.PasswordHash)),
                Encoding.ASCII.GetBytes(ids.PasswordStamp)))
        {
            return signInRequired;
        }

        var pending = await db.LearnerRegistrationProfiles.AsNoTracking()
            .AnyAsync(p => p.ApplicationUserAccountId == account.Id && p.LearnerUserId == ids.LearnerUserId && p.AccountSetupPending, ct);
        if (!pending) return signInRequired;

        try
        {
            // The signed link was emailed to the mailbox and the account is still setup-pending: same mailbox proof as the code.
            var session = await auth.CompleteDirectSignInAsync(account.Id, markEmailVerified: false, ct, mailboxProven: true);
            session = session with { CurrentUser = session.CurrentUser with { AccountSetupPending = true } };
            return new { status = "signed_in", session };
        }
        catch (Exception ex) when (ex is DeviceVerificationRequiredException or DeviceChangeCooldownException or MfaChallengeRequiredException or ApiException)
        {
            return signInRequired;
        }
    }

    // ── internals ────────────────────────────────────────────────────────

    private void EnsureEnabled()
    {
        if (!Tunables.AdsPageEnabled.Value)
        {
            throw ApiException.NotFound("ads_page_disabled", "This page is not available.");
        }
    }

    /// <summary>Bot protection without a third-party widget (same pattern as webinars): a hidden field and a signed page-load time.</summary>
    private void CheckHuman(string? formToken, string? honeypot)
    {
        var refusal = ApiException.Validation("bot_check_failed", "We could not accept this form. Please reload the page and try again.");
        if (!string.IsNullOrEmpty(honeypot) || string.IsNullOrWhiteSpace(formToken)) throw refusal;
        try
        {
            var issued = long.Parse(FormProtector.Unprotect(formToken, out _), NumberStyles.Integer, CultureInfo.InvariantCulture);
            if (clock.GetUtcNow() - new DateTimeOffset(issued, TimeSpan.Zero) < TimeSpan.FromSeconds(Tunables.AdsMinFormSeconds.Value))
            {
                throw refusal;
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or OverflowException)
        {
            throw refusal;
        }
    }

    private static ApiException Cooldown(DateTimeOffset lastSent, DateTimeOffset now)
    {
        var wait = Math.Max(1, (int)Math.Ceiling((TimeSpan.FromSeconds(ResendCooldownSeconds) - (now - lastSent)).TotalSeconds));
        return ApiException.TooManyRequests("otp_send_cooldown", $"A code was just sent. Please wait {wait} seconds before requesting another.");
    }

    private async Task<GuestCheckoutChallenge?> FindOpenChallengeAsync(string? challengeId, CancellationToken ct)
    {
        var id = (challengeId ?? string.Empty).Trim();
        if (id.Length is 0 or > 64) return null;
        return await db.GuestCheckoutChallenges.FirstOrDefaultAsync(c => c.Id == id && c.ConsumedAt == null, ct);
    }

    /// <summary>Saves the new code hash BEFORE sending, then sends; a failed send rolls the count back so the visitor can retry.</summary>
    private async Task IssueAndSendAsync(GuestCheckoutChallenge challenge, DateTimeOffset now, CancellationToken ct)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        challenge.CodeHash = HashOfCode(challenge.Id, challenge.EmailNormalized, code);
        challenge.SendCount++;
        challenge.LastSentAt = now;
        await db.SaveChangesAsync(ct);

        try
        {
            const string subject = "Your OET with Dr Ahmed Hesham checkout code";
            var encoder = HtmlEncoder.Default;
            var expires = challenge.ExpiresAt.ToString("HH:mm 'UTC'", CultureInfo.InvariantCulture);
            await emailSender.SendAsync(new EmailMessage(
                challenge.Email,
                subject,
                $"Hello {challenge.FullName},\n\nYour checkout code is {code}.\nIt expires at {expires}.\n\nIf you did not request this, you can ignore this message.",
                HtmlBody: $"<div style=\"font-family:Arial,sans-serif;line-height:1.6;color:#10233f\"><h2>{encoder.Encode(subject)}</h2><p>Hello {encoder.Encode(challenge.FullName)},</p><p>Your checkout code is <strong>{code}</strong>.</p><p>It expires at {encoder.Encode(expires)}.</p><p>If you did not request this, you can ignore this message.</p></div>",
                TemplateKey: EmailTemplateKeys.EmailVerificationOtp,
                TemplateParameters: new Dictionary<string, object?>
                {
                    ["email"] = challenge.Email,
                    ["displayName"] = challenge.FullName,
                    ["otpCode"] = code,
                    ["expiresAt"] = challenge.ExpiresAt.ToString("O"),
                }), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ads checkout code email could not be sent for challenge {ChallengeId}.", challenge.Id);
            challenge.LastSentAt = null;
            challenge.SendCount = Math.Max(0, challenge.SendCount - 1);
            await db.SaveChangesAsync(CancellationToken.None);
            throw ApiException.ServiceUnavailable("otp_send_failed", "We could not send the code right now. Please try again in a moment.");
        }
    }

    private static string HashOfCode(string challengeId, string emailNormalized, string code)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"ads_checkout:{challengeId}:{emailNormalized}:{code}")));

    private AdsCodeChallengeResponse ToResponse(GuestCheckoutChallenge challenge)
        => new(challenge.Id, AuthEmailAddress.Mask(challenge.Email), challenge.ExpiresAt, ResendCooldownSeconds);

    private string? HashIp()
    {
        var ip = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
        return string.IsNullOrWhiteSpace(ip) ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ip)))[..64];
    }

    private sealed record StoredContext(
        string? ProfessionId, string? ExamFormat, string? ProductCode, string? ProductKind,
        string? Country, string? DisplayCurrency, Dictionary<string, string>? Attribution);

    private static string SerializeContext(AdsCheckoutContext? context)
    {
        if (context is null) return "{}";
        static string? Clip(string? value, int max)
        {
            var trimmed = (value ?? string.Empty).Trim();
            return trimmed.Length == 0 ? null : trimmed.Length <= max ? trimmed : trimmed[..max];
        }

        var format = (context.ExamFormat ?? string.Empty).Trim().ToLowerInvariant();
        var professionId = Clip(context.ProfessionId, 32)?.ToLowerInvariant();
        // Product rule 5 Dec 2026: Paper-Based is Medicine and Nursing only. A Paper choice for any other profession (a stale offer,
        // an old link, a hand-edited request) is stored as Computer-Based, which is what that profession is offered.
        if (format == ExamFormatPaper && !OetLearner.Api.Services.Entitlements.ExamFormatPolicy.IsPaperEligible(professionId))
        {
            format = ExamFormatComputer;
        }

        var kind = (context.ProductKind ?? string.Empty).Trim().ToLowerInvariant();
        var country = (context.Country ?? string.Empty).Trim().ToUpperInvariant();
        var stored = new StoredContext(
            professionId,
            format is ExamFormatComputer or ExamFormatPaper ? format : null,
            Clip(context.ProductCode, 64),
            kind is "plan" or "addon" ? kind : null,
            country.Length == 2 && country.All(char.IsLetter) ? country : null,
            AdsCurrency.NormalizeDisplayCurrency(context.DisplayCurrency),
            AdsAttribution.Clean(context.Attribution));
        var json = JsonSerializer.Serialize(stored);
        return json.Length <= 8000 ? json : JsonSerializer.Serialize(stored with { Attribution = null });
    }

    private static StoredContext ReadContext(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<StoredContext>(string.IsNullOrWhiteSpace(json) ? "{}" : json)
                ?? new StoredContext(null, null, null, null, null, null, null);
        }
        catch (JsonException)
        {
            return new StoredContext(null, null, null, null, null, null, null);
        }
    }

    /// <summary>
    /// The code proves the mailbox (as a reset link does), so it may sign in only an ordinary, active learner account without MFA.
    /// Staff, MFA, locked or deleted accounts always use the normal sign-in.
    /// </summary>
    private async Task<bool> CanSignInByCodeAsync(ApplicationUserAccount account, DateTimeOffset now, CancellationToken ct)
    {
        // An existing account whose email was never verified may have been registered by someone else with this address
        // (pre-account takeover): the code must not sign the mailbox owner into it. Normal sign-in / Forgot Password handles it.
        if (account.DeletedAt is not null
            || account.EmailVerifiedAt is null
            || account.AuthenticatorEnabledAt is not null
            || (account.LockoutUntil is { } lockout && lockout > now)
            || !string.Equals(account.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal))
        {
            return false;
        }

        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.AuthAccountId == account.Id, ct);
        return learner is not null && string.Equals(learner.AccountStatus, "active", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The quiet account: email-verified, no password anyone knows, <c>AccountSetupPending</c>, the chosen profession and exam format.
    /// Account, learner and registration profile are written in one SaveChanges. A concurrent creation for the same email
    /// resolves to the account that won.
    /// </summary>
    private async Task<ApplicationUserAccount> CreateQuietAccountAsync(GuestCheckoutChallenge challenge, StoredContext context, DateTimeOffset now, CancellationToken ct)
    {
        var professionId = context.ProfessionId is { } p && CandidateProfileService.OetProfessionIds.Contains(p, StringComparer.Ordinal) ? p : null;
        var nameParts = challenge.FullName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var firstName = nameParts.Length > 0 ? nameParts[0] : challenge.FullName;
        var lastName = nameParts.Length > 1 ? nameParts[1] : string.Empty;
        var attribution = context.Attribution ?? new Dictionary<string, string>();
        static string? Attr(Dictionary<string, string> values, string key, int max)
            => values.TryGetValue(key, out var value) ? (value.Length <= max ? value : value[..max]) : null;

        var account = new ApplicationUserAccount
        {
            Id = $"auth_{Guid.NewGuid():N}",
            Email = challenge.Email,
            NormalizedEmail = challenge.EmailNormalized,
            Role = ApplicationUserRoles.Learner,
            EmailVerifiedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        // Nobody knows this password; the customer sets their own in "Complete my registration" (or Forgot Password).
        account.PasswordHash = passwordHasher.HashPassword(account, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

        var learner = new LearnerUser
        {
            Id = $"learner_{Guid.NewGuid():N}",
            AuthAccountId = account.Id,
            Role = ApplicationUserRoles.Learner,
            DisplayName = challenge.FullName.Length <= 128 ? challenge.FullName : challenge.FullName[..128],
            Email = account.Email,
            ActiveProfessionId = professionId,
            CreatedAt = now,
            LastActiveAt = now,
        };

        var profile = new LearnerRegistrationProfile
        {
            Id = $"signup_{Guid.NewGuid():N}",
            ApplicationUserAccountId = account.Id,
            LearnerUserId = learner.Id,
            FirstName = firstName.Length <= 128 ? firstName : firstName[..128],
            LastName = lastName.Length <= 128 ? lastName : lastName[..128],
            ProfessionId = professionId,
            SessionId = string.Empty,
            MobileNumber = string.Empty,
            RegistrationMethod = "ads_checkout",
            AccountSetupPending = true,
            WelcomeEligible = false,
            AgreeToTerms = false,
            AgreeToPrivacy = false,
            UtmSource = Attr(attribution, "utm_source", 128),
            UtmMedium = Attr(attribution, "utm_medium", 128),
            UtmCampaign = Attr(attribution, "utm_campaign", 256),
            UtmTerm = Attr(attribution, "utm_term", 128),
            UtmContent = Attr(attribution, "utm_content", 128),
            ReferrerUrl = Attr(attribution, "referrer", 512),
            LandingPath = Attr(attribution, "landingPath", 512),
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.ApplicationUserAccounts.Add(account);
        db.Users.Add(learner);
        db.LearnerRegistrationProfiles.Add(profile);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request created this email's account a moment ago: use that one (it is checked like any existing account).
            db.ChangeTracker.Clear();
            var existing = await db.ApplicationUserAccounts.FirstAsync(a => a.NormalizedEmail == challenge.EmailNormalized, ct);
            if (!await CanSignInByCodeAsync(existing, now, ct))
            {
                throw ApiException.Conflict("requires_sign_in", "Please sign in to continue.");
            }
            return existing;
        }

        // The chosen profession and exam format go to the learner goal through the normal goals path (it validates the format).
        // Best effort: a refused goal never blocks the checkout; the registration page asks again.
        try
        {
            await learners.PatchGoalsAsync(learner.Id, new PatchGoalsRequest(
                ProfessionId: professionId,
                TargetExamDate: null,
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
                TargetExamMode: context.ExamFormat), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ads checkout goal could not be saved for new learner {LearnerId}.", learner.Id);
            // Never let a half-applied goal change ride along with the next save.
            db.ChangeTracker.Clear();
        }

        return account;
    }
}

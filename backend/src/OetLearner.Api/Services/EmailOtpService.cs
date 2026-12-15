using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Otp;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services;

public sealed class EmailOtpService(
    LearnerDbContext db,
    IOptions<AuthTokenOptions> authTokenOptions,
    IEmailSender emailSender,
    TimeProvider timeProvider,
    IOtpDeliveryOrchestrator? otpDelivery = null,
    IRuntimeSettingsProvider? runtimeSettings = null,
    IFirebaseSmsOtpClient? firebaseSms = null)
{
    public const string EmailVerificationPurpose = "verify_email";
    public const string PasswordResetPurpose = "reset_password";
    public const string DeviceTrustPurpose = "trust_device";
    internal const string FirebaseSmsSentinelCode = "external:firebase_sms";
    private static int RetryAfterSeconds => OetLearner.Api.Services.TunableConfig.Tunables.SecurityOtpResendCooldownSeconds.Value;
    // H2 (security): cap wrong-code guesses per challenge. 6-digit codes in a
    // 10-minute lifetime + only IP rate limiting left OTP/reset codes brute
    // forceable. Hard-cap attempts; after the cap the challenge is invalidated
    // and the user must request a new code.
    private static int MaxOtpAttempts => OetLearner.Api.Services.TunableConfig.Tunables.SecurityOtpMaxAttempts.Value;

    private readonly TimeSpan _otpLifetime = authTokenOptions.Value.OtpLifetime;

    // Server-side anti-flood: one OTP email per account per minute. Client
    // double-clicks and network retries can never beat this.
    private static TimeSpan ResendCooldown => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SecurityOtpResendCooldownSeconds.Value);
    private static readonly SemaphoreSlim NonPostgresOtpIssuanceGate = new(1, 1);

    public async Task<OtpChallengeResponse> RequestEmailVerificationOtpAsync(
        string email,
        CancellationToken cancellationToken = default,
        bool forceNew = false)
    {
        var normalizedEmail = AuthEmailAddress.NormalizeOrThrow(email);
        var account = await db.ApplicationUserAccounts
            .SingleOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var expiresAt = now.Add(_otpLifetime);

        // M1 (security): do not disclose account existence. Mirror the
        // password-reset flow: when the account does not exist, return a
        // synthetic masked response instead of a 404.
        if (account is null)
        {
            return new OtpChallengeResponse(
                Guid.NewGuid().ToString(),
                EmailVerificationPurpose,
                "email",
                AuthEmailAddress.Mask(email),
                expiresAt,
                RetryAfterSeconds);
        }

        return await ExecuteWithOtpIssuanceLockAsync(
            account.Id,
            EmailVerificationPurpose,
            () => IssueEmailVerificationOtpLockedAsync(account, forceNew, cancellationToken),
            cancellationToken);
    }

    private async Task<OtpChallengeResponse> IssueEmailVerificationOtpLockedAsync(
        ApplicationUserAccount account,
        bool forceNew,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var expiresAt = now.Add(_otpLifetime);
        var pendingChallenges = await db.EmailOtpChallenges
            .Where(x => x.ApplicationUserAccountId == account.Id && x.Purpose == EmailVerificationPurpose && x.VerifiedAt == null)
            .ToListAsync(cancellationToken);

        // Remounts / auto-send must not rotate a still-valid code. Students
        // were typing the first email into a newer challenge. Explicit Resend
        // (forceNew) still issues a fresh code.
        var latest = pendingChallenges
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefault();

        if (latest is { SentAt: null })
        {
            // A previous request created this challenge but died before the
            // email went out (timeout, crash, Brevo outage). Finish that send
            // instead of silently returning a code that never arrived.
            await SendVerificationEmailAsync(latest.Id, account.Email, cancellationToken);
            latest.SentAt = now;
            latest.DeliveryStatus = "accepted";
            latest.DeliveryUpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);

            return new OtpChallengeResponse(
                latest.Id.ToString(),
                EmailVerificationPurpose,
                "email",
                AuthEmailAddress.Mask(account.Email),
                latest.ExpiresAt,
                RetryAfterSeconds);
        }

        if (!forceNew)
        {
            var reusable = pendingChallenges
                .Where(x => x.SentAt != null && x.ExpiresAt > now && x.AttemptCount < MaxOtpAttempts)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault();

            if (reusable is not null)
            {
                return new OtpChallengeResponse(
                    reusable.Id.ToString(),
                    EmailVerificationPurpose,
                    reusable.DeliveryChannel ?? "email",
                    reusable.DestinationHint ?? AuthEmailAddress.Mask(account.Email),
                    reusable.ExpiresAt,
                    RetryAfterSeconds);
            }
        }

        EnforceResendCooldownOrThrow(pendingChallenges, now);

        var challengeId = Guid.NewGuid();

        if (pendingChallenges.Count > 0)
        {
            db.EmailOtpChallenges.RemoveRange(pendingChallenges);
        }

        var otpCode = GenerateSixDigitCode();
        var challenge = new EmailOtpChallenge
        {
            Id = challengeId,
            ApplicationUserAccountId = account.Id,
            Purpose = EmailVerificationPurpose,
            CodeHash = HashOtp(challengeId, otpCode, account.Id, EmailVerificationPurpose),
            AttemptCount = 0,
            CreatedAt = now,
            ExpiresAt = expiresAt,
            Provider = EmailOtpProviders.BrevoEmail,
            DeliveryChannel = "email",
            DestinationHint = AuthEmailAddress.Mask(account.Email)
        };

        // Save BEFORE sending. If the process dies mid-send, the next request
        // sees SentAt == null and completes the send instead of issuing a
        // second code — the old order could orphan a challenge whose email
        // never left the building.
        db.EmailOtpChallenges.Add(challenge);
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await SendVerificationEmailAsync(challengeId, account.Email, cancellationToken);
            challenge.SentAt = timeProvider.GetUtcNow();
            challenge.DeliveryStatus = "accepted";
            challenge.DeliveryUpdatedAt = challenge.SentAt;
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // PostgreSQL rolls the replacement back with the surrounding
            // advisory-lock transaction. Test/desktop providers do not have
            // that transaction, so restore the prior challenge explicitly.
            if (db.Database.CurrentTransaction is null)
            {
                db.ChangeTracker.Clear();
                var failedReplacements = await db.EmailOtpChallenges
                    .Where(x => x.ApplicationUserAccountId == account.Id
                        && x.Purpose == EmailVerificationPurpose
                        && x.VerifiedAt == null)
                    .ToListAsync(CancellationToken.None);
                db.EmailOtpChallenges.RemoveRange(failedReplacements);
                account.EmailOtpChallenges.Clear();
                db.Entry(account).State = EntityState.Unchanged;
                db.EmailOtpChallenges.AddRange(pendingChallenges);
                await db.SaveChangesAsync(CancellationToken.None);
            }

            throw;
        }

        return new OtpChallengeResponse(
            challengeId.ToString(),
            EmailVerificationPurpose,
            "email",
            AuthEmailAddress.Mask(account.Email),
            expiresAt,
            RetryAfterSeconds);
    }

    /// <summary>
    /// Sends the verification email for an already-persisted challenge.
    /// Centralised so both the fresh-send and unsent-recovery paths share one
    /// template/parameter set — a mismatch there would produce codes that
    /// verify against a different hash than the email shows.
    /// </summary>
    private async Task SendVerificationEmailAsync(Guid challengeId, string toEmail, CancellationToken cancellationToken)
    {
        var normalizedEmail = AuthEmailAddress.NormalizeOrThrow(toEmail);
        var account = await db.ApplicationUserAccounts
            .SingleOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken)
            ?? throw new InvalidOperationException($"OTP send for missing account {normalizedEmail}");

        var challenge = await db.EmailOtpChallenges
            .SingleAsync(x => x.Id == challengeId, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var otpCode = GenerateSixDigitCode();
        challenge.CodeHash = HashOtp(challenge.Id, otpCode, account.Id, EmailVerificationPurpose);
        challenge.AttemptCount = 0;
        await db.SaveChangesAsync(cancellationToken);

        const string subject = "Verify your email address";
        await emailSender.SendAsync(new EmailMessage(
            account.Email,
            subject,
            BuildTextBody(account.Email, otpCode, challenge.ExpiresAt),
            HtmlBody: BuildHtmlBody(subject, account.Email, otpCode, challenge.ExpiresAt),
            TemplateKey: EmailTemplateKeys.EmailVerificationOtp,
            TemplateParameters: new Dictionary<string, object?>
            {
                ["email"] = account.Email,
                ["displayName"] = BuildDisplayName(account.Email),
                ["otpCode"] = otpCode,
                ["expiresAt"] = challenge.ExpiresAt.ToString("O")
            }), cancellationToken);
    }

    public async Task<ApplicationUserAccount> VerifyEmailVerificationOtpAsync(string email, string code, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw ApiException.Validation("otp_code_required", "Verification code is required.");
        }

        var normalizedEmail = AuthEmailAddress.NormalizeOrThrow(email);
        var account = await db.ApplicationUserAccounts
            .SingleOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken);

        // M1 (security): use a generic invalid-code error for a missing account
        // so this endpoint does not disclose whether the email is registered.
        if (account is null)
        {
            throw ApiException.Validation("invalid_otp_code", "The verification code is invalid.");
        }

        var challenge = await db.EmailOtpChallenges
            .Where(x => x.ApplicationUserAccountId == account.Id
                && x.Purpose == EmailVerificationPurpose
                && x.VerifiedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (challenge is null)
        {
            // Idempotency for duplicate submits: a mobile client can race an
            // auto-submit against the on-screen keyboard's own "Go"/"Done"
            // implicit form submission (or retry after a dropped response on
            // a flaky connection), sending the SAME code twice. The first
            // request already verified the account and consumed the
            // challenge, so a resubmission of that exact code is a replay of
            // an already-successful verification, not an invalid one — treat
            // it as success instead of surfacing "The OTP is invalid" for a
            // verification that already happened.
            // Do NOT gate this on account.EmailVerifiedAt. `account` was
            // materialised into THIS request's scoped DbContext before the
            // winning duplicate committed, and EF Core's identity resolution
            // does not overwrite an already-tracked instance on re-query — so
            // the in-memory copy still reads EmailVerifiedAt == null and the
            // old pre-condition skipped the replay check for exactly the
            // CONCURRENT case it was written for (it only ever helped the
            // strictly sequential one). The lookup below is safe to run
            // unconditionally: it constant-time compares the presented code
            // against the specific challenge that verified this account, so a
            // caller without the real code still gets invalid_otp_code.
            var alreadyVerifiedMatch = await FindMatchingVerifiedChallengeAsync(
                account.Id, EmailVerificationPurpose, code, cancellationToken);
            if (alreadyVerifiedMatch is not null)
            {
                // Refresh the stale snapshot before returning: AuthService
                // builds CurrentUserResponse straight off this instance
                // (VerifyEmailOtpAsync -> ResolveSubjectAsync -> BuildSubjectAsync
                // reads account.EmailVerifiedAt), so returning it unrefreshed
                // answers 200 OK with isEmailVerified=false and bounces the
                // learner right back onto the verify screen.
                await db.Entry(account).ReloadAsync(cancellationToken);
                return account;
            }

            throw ApiException.Validation("invalid_otp_code", "The verification code is invalid.");
        }

        var now = timeProvider.GetUtcNow();
        if (challenge.ExpiresAt <= now)
        {
            throw ApiException.Validation("expired_otp_code", "The verification code has expired.");
        }

        // H2 (security): enforce the per-challenge attempt cap before any
        // further comparison. Over-the-cap presentations do not leak further
        // information about the stored code.
        if (challenge.AttemptCount >= MaxOtpAttempts)
        {
            throw ApiException.Validation("otp_attempts_exceeded", "Too many invalid attempts. Request a new code.");
        }

        // Email verification is always a local hash compare. SMS must never
        // mark EmailVerifiedAt.
        var codeHash = HashOtp(challenge.Id, VerificationCodeDigits.Normalize(code), account.Id, EmailVerificationPurpose);
        // M6 (security): constant-time comparison of the hex-encoded hashes to
        // avoid any micro-timing leak around the stored code hash.
        if (!FixedTimeHexEquals(challenge.CodeHash, codeHash))
        {
            challenge.AttemptCount += 1;
            await db.SaveChangesAsync(cancellationToken);
            throw ApiException.Validation("invalid_otp_code", "The verification code is invalid.");
        }

        challenge.VerifiedAt = now;
        account.EmailVerifiedAt ??= now;
        account.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);

        return account;
    }

    /// <summary>
    /// Looks up the most recently verified challenge for this account/purpose
    /// and checks whether the presented code is the exact code that verified
    /// it. Used only to make a duplicate/replayed verify request idempotent —
    /// it never widens what counts as a correct code, since the hash is still
    /// scoped to that specific (now-consumed) challenge and compared in
    /// constant time.
    /// </summary>
    private async Task<EmailOtpChallenge?> FindMatchingVerifiedChallengeAsync(
        string accountId, string purpose, string code, CancellationToken cancellationToken)
    {
        var lastVerified = await db.EmailOtpChallenges
            .Where(x => x.ApplicationUserAccountId == accountId && x.Purpose == purpose && x.VerifiedAt != null)
            .OrderByDescending(x => x.VerifiedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (lastVerified is null)
        {
            return null;
        }

        var presentedHash = HashOtp(lastVerified.Id, VerificationCodeDigits.Normalize(code), accountId, purpose);
        return FixedTimeHexEquals(lastVerified.CodeHash, presentedHash) ? lastVerified : null;
    }

    public async Task<OtpChallengeResponse> RequestPasswordResetOtpAsync(
        string email,
        CancellationToken cancellationToken = default,
        string? recaptchaToken = null)
    {
        var normalizedEmail = AuthEmailAddress.NormalizeOrThrow(email);
        var account = await db.ApplicationUserAccounts
            .SingleOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var expiresAt = now.Add(_otpLifetime);

        if (account is null)
        {
            return new OtpChallengeResponse(
                Guid.NewGuid().ToString(),
                PasswordResetPurpose,
                "email",
                AuthEmailAddress.Mask(email),
                expiresAt,
                RetryAfterSeconds);
        }

        return await IssueChannelOtpAsync(
            account,
            PasswordResetPurpose,
            recaptchaToken,
            emailSubject: "Reset your password",
            emailText: (otpCode, challengeExpiresAt) => BuildPasswordResetTextBody(account.Email, otpCode, challengeExpiresAt),
            emailTemplate: EmailTemplateKeys.PasswordResetOtp,
            cancellationToken);
    }

    public async Task<ApplicationUserAccount> VerifyPasswordResetOtpAsync(string email, string code, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw ApiException.Validation("reset_token_required", "Password reset code is required.");
        }

        var normalizedEmail = AuthEmailAddress.NormalizeOrThrow(email);
        var account = await db.ApplicationUserAccounts
            .SingleOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken);

        if (account is null)
        {
            throw ApiException.Validation("invalid_reset_token", "The password reset token is invalid.");
        }

        const string invalidMessage =
            "The reset code is incorrect, or a newer code was sent. Use the latest code in your email, or go back and request a new one.";

        // The code is only checked at the final step, so a resend (which mints a
        // new challenge) must not strand someone typing the previous email's code:
        // accept any of the newest live challenges, newest first.
        var challenges = await db.EmailOtpChallenges
            .Where(x => x.ApplicationUserAccountId == account.Id
                && x.Purpose == PasswordResetPurpose
                && x.VerifiedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Take(3)
            .ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        if (challenges.Count == 0)
        {
            throw ApiException.Validation("invalid_reset_token", invalidMessage);
        }

        var live = challenges.Where(x => x.ExpiresAt > now).ToList();
        if (live.Count == 0)
        {
            throw ApiException.Validation("expired_reset_token", "The password reset code has expired. Go back and request a new one.");
        }

        // H2 (security): cap attempts on password reset tokens identically.
        var normalizedCode = VerificationCodeDigits.Normalize(code);
        var candidates = live.Where(x => x.AttemptCount < MaxOtpAttempts).ToList();
        foreach (var candidate in candidates)
        {
            if (await MatchesChallengeCodeAsync(candidate, account, normalizedCode, cancellationToken))
            {
                // Not saved here: the caller commits VerifiedAt together with the
                // new password, so a failure in between cannot burn a good code.
                candidate.VerifiedAt = now;
                account.UpdatedAt = now;
                return account;
            }
        }

        if (candidates.Count > 0)
        {
            candidates[0].AttemptCount += 1;
            await db.SaveChangesAsync(cancellationToken);
        }

        throw ApiException.Validation("invalid_reset_token", invalidMessage);
    }

    /// <summary>Security spec §3.2: challenge for approving sign-in from a new
    /// device. Unlike the two purposes above, the account is already known
    /// (resolved mid-sign-in via the device challenge token) — no separate
    /// email-based lookup or account-enumeration guard is needed here.</summary>
    public async Task<OtpChallengeResponse> RequestDeviceTrustOtpAsync(
        ApplicationUserAccount account,
        CancellationToken cancellationToken = default,
        string? recaptchaToken = null)
    {
        return await IssueChannelOtpAsync(
            account,
            DeviceTrustPurpose,
            recaptchaToken,
            emailSubject: "Approve this new device",
            emailText: (otpCode, expiresAt) => $"Hello {BuildDisplayName(account.Email)},\n\nA sign-in from a new device needs approval. Your code is {otpCode}.\nIt expires at {FormatExpiry(expiresAt)}.\n\nIf this wasn't you, do not share this code and consider changing your password.",
            emailTemplate: EmailTemplateKeys.EmailVerificationOtp,
            cancellationToken);
    }

    public async Task VerifyDeviceTrustOtpAsync(
        ApplicationUserAccount account, string code, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw ApiException.Validation("otp_code_required", "Verification code is required.");
        }

        var challenge = await db.EmailOtpChallenges
            .Where(x => x.ApplicationUserAccountId == account.Id
                && x.Purpose == DeviceTrustPurpose
                && x.VerifiedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (challenge is null)
        {
            throw ApiException.Validation("invalid_otp_code", "The verification code is invalid.");
        }

        var now = timeProvider.GetUtcNow();
        if (challenge.ExpiresAt <= now)
        {
            throw ApiException.Validation("expired_otp_code", "The verification code has expired.");
        }

        if (challenge.AttemptCount >= MaxOtpAttempts)
        {
            throw ApiException.Validation("otp_attempts_exceeded", "Too many invalid attempts. Request a new code.");
        }

        if (!await MatchesChallengeCodeAsync(challenge, account, VerificationCodeDigits.Normalize(code), cancellationToken))
        {
            challenge.AttemptCount += 1;
            await db.SaveChangesAsync(cancellationToken);
            throw ApiException.Validation("invalid_otp_code", "The verification code is invalid.");
        }

        challenge.VerifiedAt = now;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<OtpChallengeResponse> IssueChannelOtpAsync(
        ApplicationUserAccount account,
        string purpose,
        string? recaptchaToken,
        string emailSubject,
        Func<string, DateTimeOffset, string> emailText,
        string emailTemplate,
        CancellationToken cancellationToken)
    {
        return await ExecuteWithOtpIssuanceLockAsync(
            account.Id,
            purpose,
            () => IssueChannelOtpLockedAsync(
                account,
                purpose,
                recaptchaToken,
                emailSubject,
                emailText,
                emailTemplate,
                cancellationToken),
            cancellationToken);
    }

    private async Task<OtpChallengeResponse> IssueChannelOtpLockedAsync(
        ApplicationUserAccount account,
        string purpose,
        string? recaptchaToken,
        string emailSubject,
        Func<string, DateTimeOffset, string> emailText,
        string emailTemplate,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var expiresAt = now.Add(_otpLifetime);
        var challengeId = Guid.NewGuid();
        var pendingChallenges = await db.EmailOtpChallenges
            .Where(x => x.ApplicationUserAccountId == account.Id && x.Purpose == purpose && x.VerifiedAt == null)
            .ToListAsync(cancellationToken);

        // Unsent-recovery: a previous request persisted its challenge but died
        // before the email left (timeout, crash, provider outage between save
        // and send). Complete THAT send instead of minting a second code —
        // otherwise the inbox holds a code with no live challenge row and
        // verification reports "invalid". Mirrors the SentAt == null recovery
        // in IssueEmailVerificationOtpLockedAsync. Firebase-SMS rows are
        // excluded: their code lives with the provider, not in CodeHash, so a
        // locally-generated email code could never verify against them.
        var unsent = pendingChallenges
            .Where(x => x.SentAt == null && !IsFirebaseSmsChallenge(x) && x.ExpiresAt > now && x.AttemptCount < MaxOtpAttempts)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefault();

        if (unsent is not null)
        {
            await SendChannelEmailAsync(unsent, account, emailSubject, emailText, emailTemplate, cancellationToken);
            unsent.SentAt = timeProvider.GetUtcNow();
            unsent.DeliveryStatus = "accepted";
            unsent.DeliveryUpdatedAt = unsent.SentAt;
            await db.SaveChangesAsync(cancellationToken);

            return new OtpChallengeResponse(
                unsent.Id.ToString(),
                purpose,
                unsent.DeliveryChannel ?? "email",
                unsent.DestinationHint ?? AuthEmailAddress.Mask(account.Email),
                unsent.ExpiresAt,
                RetryAfterSeconds);
        }

        var reusable = pendingChallenges
            .Where(x => x.SentAt != null && x.ExpiresAt > now && x.AttemptCount < MaxOtpAttempts)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefault();

        if (reusable is not null)
        {
            // Only rows with a recorded send are reusable without sending.
            // Rows still missing SentAt are handled by the unsent-recovery
            // branch above (email) or replaced below (legacy pre-fix Firebase
            // rows, long expired in practice).
            var sentAt = reusable.SentAt ?? reusable.CreatedAt;
            if (now - sentAt < ResendCooldown)
            {
                return new OtpChallengeResponse(
                    reusable.Id.ToString(),
                    purpose,
                    reusable.DeliveryChannel ?? "email",
                    reusable.DestinationHint ?? AuthEmailAddress.Mask(account.Email),
                    reusable.ExpiresAt,
                    RetryAfterSeconds);
            }
        }

        // Attempt exhaustion or expiry must not bypass the same 60-second
        // resend wall used by a still-reusable challenge.
        EnforceResendCooldownOrThrow(pendingChallenges, now);

        // Password reset keeps the newest previously-delivered live email code so
        // a late-arriving earlier email still works (verify accepts the newest 3).
        var keep = purpose == PasswordResetPurpose
            ? pendingChallenges
                .Where(x => x.SentAt != null && !IsFirebaseSmsChallenge(x) && x.ExpiresAt > now && x.AttemptCount < MaxOtpAttempts)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault()
            : null;
        var stale = pendingChallenges.Where(x => x != keep).ToList();
        if (stale.Count > 0)
        {
            db.EmailOtpChallenges.RemoveRange(stale);
        }

        var sms = otpDelivery is null
            ? new OtpSmsDeliveryResult(false, false, null, null)
            : await otpDelivery.TrySendFirebaseSmsAsync(account, purpose, recaptchaToken, cancellationToken);

        EmailOtpChallenge challenge;
        string deliveryChannel;
        string destinationHint;

        if (sms.Delivered && !string.IsNullOrWhiteSpace(sms.SessionInfo) && !string.IsNullOrWhiteSpace(sms.PhoneNumber))
        {
            // Firebase generated the only numeric code. Do not also email a
            // different local code for this challenge.
            challenge = new EmailOtpChallenge
            {
                Id = challengeId,
                ApplicationUserAccountId = account.Id,
                Purpose = purpose,
                CodeHash = CreateFirebaseSentinelHash(challengeId, account.Id, purpose),
                AttemptCount = 0,
                CreatedAt = now,
                ExpiresAt = expiresAt,
                Provider = EmailOtpProviders.FirebaseSms,
                DeliveryChannel = "sms",
                DestinationHint = PhoneNumberNormalizer.Mask(sms.PhoneNumber),
                ExternalSessionInfoEncrypted = runtimeSettings?.Protect(sms.SessionInfo),
                SentAt = now,
                DeliveryStatus = "accepted",
                DeliveryUpdatedAt = now
            };
            deliveryChannel = "sms";
            destinationHint = challenge.DestinationHint ?? PhoneNumberNormalizer.Mask(sms.PhoneNumber);

            // SMS provider call already succeeded above; persist the sentinel
            // row now (single SaveChanges for this branch).
            db.EmailOtpChallenges.Add(challenge);
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            challenge = new EmailOtpChallenge
            {
                Id = challengeId,
                ApplicationUserAccountId = account.Id,
                Purpose = purpose,
                CodeHash = HashOtp(challengeId, GenerateSixDigitCode(), account.Id, purpose),
                AttemptCount = 0,
                CreatedAt = now,
                ExpiresAt = expiresAt,
                Provider = EmailOtpProviders.BrevoEmail,
                DeliveryChannel = "email",
                DestinationHint = AuthEmailAddress.Mask(account.Email)
            };

            // Persist BEFORE sending. If the process dies mid-send, the next
            // request finds this row with SentAt == null and completes the
            // send (see the unsent-recovery branch above) instead of leaving
            // a delivered code with no live challenge — which verified as
            // "invalid". On PostgreSQL the surrounding advisory-lock
            // transaction rolls a failed send back automatically; on other
            // providers the SentAt == null row is the recovery record.
            db.EmailOtpChallenges.Add(challenge);
            await db.SaveChangesAsync(cancellationToken);

            await SendChannelEmailAsync(challenge, account, emailSubject, emailText, emailTemplate, cancellationToken);

            challenge.SentAt = timeProvider.GetUtcNow();
            challenge.DeliveryStatus = "accepted";
            challenge.DeliveryUpdatedAt = challenge.SentAt;
            await db.SaveChangesAsync(cancellationToken);

            deliveryChannel = "email";
            destinationHint = AuthEmailAddress.Mask(account.Email);
        }

        return new OtpChallengeResponse(
            challengeId.ToString(),
            purpose,
            deliveryChannel,
            destinationHint,
            expiresAt,
            RetryAfterSeconds);
    }

    /// <summary>
    /// (Re)generates the numeric code for an already-persisted email
    /// challenge and sends it. The new hash is saved BEFORE the provider
    /// call, so even a crash between send and the caller's SentAt stamp
    /// leaves a row whose hash matches the delivered code — the next request
    /// then regenerates and re-sends rather than stranding an "invalid" code
    /// in the inbox. Centralised so the fresh-send and unsent-recovery paths
    /// share one template/parameter set — a mismatch there would produce
    /// codes that verify against a different hash than the email shows.
    /// </summary>
    private async Task SendChannelEmailAsync(
        EmailOtpChallenge challenge,
        ApplicationUserAccount account,
        string emailSubject,
        Func<string, DateTimeOffset, string> emailText,
        string emailTemplate,
        CancellationToken cancellationToken)
    {
        var otpCode = GenerateSixDigitCode();
        challenge.CodeHash = HashOtp(challenge.Id, otpCode, account.Id, challenge.Purpose);
        challenge.AttemptCount = 0;
        await db.SaveChangesAsync(cancellationToken);

        await emailSender.SendAsync(new EmailMessage(
            account.Email,
            emailSubject,
            emailText(otpCode, challenge.ExpiresAt),
            HtmlBody: BuildHtmlBody(emailSubject, account.Email, otpCode, challenge.ExpiresAt),
            TemplateKey: emailTemplate,
            TemplateParameters: new Dictionary<string, object?>
            {
                ["email"] = account.Email,
                ["displayName"] = BuildDisplayName(account.Email),
                ["otpCode"] = otpCode,
                ["expiresAt"] = challenge.ExpiresAt.ToString("O")
            }), cancellationToken);
    }

    private static void EnforceResendCooldownOrThrow(
        IReadOnlyCollection<EmailOtpChallenge> pendingChallenges,
        DateTimeOffset now)
    {
        var lastSentAt = pendingChallenges
            .Where(x => x.SentAt is not null)
            .Max(x => x.SentAt);

        if (lastSentAt is { } sentAt && now - sentAt < ResendCooldown)
        {
            throw ApiException.Validation(
                "otp_send_cooldown",
                $"A verification code was just sent. Please wait {(int)Math.Ceiling((ResendCooldown - (now - sentAt)).TotalSeconds)} seconds before requesting another.");
        }
    }

    private async Task<T> ExecuteWithOtpIssuanceLockAsync<T>(
        string accountId,
        string purpose,
        Func<Task<T>> operation,
        CancellationToken cancellationToken)
    {
        var isPostgres = db.Database.IsNpgsql();
        if (!isPostgres)
        {
            // SQLite and the in-memory provider have no cross-process advisory
            // locks. A process gate keeps desktop/test requests atomic.
            await NonPostgresOtpIssuanceGate.WaitAsync(cancellationToken);
        }

        await using var transaction = isPostgres && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            if (isPostgres)
            {
                // Serialize the account/purpose before reading or contacting a
                // provider. Transaction scope coordinates blue/green instances.
                var lockKey = $"otp:{accountId}:{purpose}";
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));",
                    cancellationToken);
            }

            var result = await operation();
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        finally
        {
            if (!isPostgres)
            {
                NonPostgresOtpIssuanceGate.Release();
            }
        }
    }

    private async Task<bool> MatchesChallengeCodeAsync(
        EmailOtpChallenge challenge,
        ApplicationUserAccount account,
        string code,
        CancellationToken cancellationToken)
    {
        if (IsFirebaseSmsChallenge(challenge))
        {
            return await VerifyFirebaseSmsAsync(challenge, account, code, cancellationToken);
        }

        var codeHash = HashOtp(challenge.Id, code, account.Id, challenge.Purpose);
        return FixedTimeHexEquals(challenge.CodeHash, codeHash);
    }

    private async Task<bool> VerifyFirebaseSmsAsync(
        EmailOtpChallenge challenge,
        ApplicationUserAccount account,
        string code,
        CancellationToken cancellationToken)
    {
        if (firebaseSms is null || runtimeSettings is null)
        {
            return false;
        }

        var sessionInfo = runtimeSettings.Unprotect(challenge.ExternalSessionInfoEncrypted);
        var webKey = (await runtimeSettings.GetAsync(cancellationToken)).FirebaseOtp.WebApiKey;
        if (string.IsNullOrWhiteSpace(sessionInfo) || string.IsNullOrWhiteSpace(webKey))
        {
            return false;
        }

        var result = await firebaseSms.VerifyCodeAsync(sessionInfo, code, webKey, cancellationToken);
        if (!result.Success)
        {
            return false;
        }

        var storedPhone = await db.LearnerRegistrationProfiles
            .AsNoTracking()
            .Where(x => x.ApplicationUserAccountId == account.Id)
            .Select(x => x.MobileNumber)
            .FirstOrDefaultAsync(cancellationToken);
        var expected = PhoneNumberNormalizer.TryNormalize(storedPhone);
        var actual = PhoneNumberNormalizer.TryNormalize(result.PhoneNumber);
        return expected is not null
            && actual is not null
            && string.Equals(expected, actual, StringComparison.Ordinal);
    }

    private static bool IsFirebaseSmsChallenge(EmailOtpChallenge challenge)
        => string.Equals(challenge.Provider, EmailOtpProviders.FirebaseSms, StringComparison.Ordinal)
           || (string.Equals(challenge.DeliveryChannel, "sms", StringComparison.Ordinal)
               && !string.IsNullOrWhiteSpace(challenge.ExternalSessionInfoEncrypted));

    internal static string CreateFirebaseSentinelHash(Guid challengeId, string accountId, string purpose)
        => HashOtp(challengeId, FirebaseSmsSentinelCode, accountId, purpose);

    private static string GenerateSixDigitCode()
        => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    internal static string HashOtp(Guid challengeId, string code, string accountId, string purpose)
    {
        var payload = $"{challengeId:N}:{accountId}:{purpose}:{code}";
        var bytes = Encoding.UTF8.GetBytes(payload);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    // Codes live for minutes, so the time alone is enough; UTC is stated because the reader's zone is unknown here.
    private static string FormatExpiry(DateTimeOffset expiresAt)
        => expiresAt.ToUniversalTime().ToString("HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);

    private static string BuildTextBody(string displayName, string otpCode, DateTimeOffset expiresAt)
        => $"Hello {displayName},\n\nYour OET with Dr Ahmed Hesham verification code is {otpCode}.\nIt expires at {FormatExpiry(expiresAt)}.\n\nIf you did not request this, you can ignore this message.";

    private static string BuildPasswordResetTextBody(string displayName, string otpCode, DateTimeOffset expiresAt)
        => $"Hello {displayName},\n\nYour OET with Dr Ahmed Hesham password reset code is {otpCode}.\nIt expires at {FormatExpiry(expiresAt)}.\n\nIf you did not request this, you can ignore this message.";

    // M8 (security): HTML-encode every runtime-interpolated value. The email
    // local-part (used as displayName) is attacker-controllable at registration
    // time, and HTML-injection in transactional email bodies is cheap to fix.
    private static string BuildHtmlBody(string title, string displayName, string otpCode, DateTimeOffset expiresAt)
    {
        var encoder = HtmlEncoder.Default;
        return $"<div style=\"font-family:Arial,sans-serif;line-height:1.6;color:#10233f\"><h2>{encoder.Encode(title)}</h2><p>Hello {encoder.Encode(displayName)},</p><p>Your OET with Dr Ahmed Hesham code is <strong>{encoder.Encode(otpCode)}</strong>.</p><p>It expires at {encoder.Encode(FormatExpiry(expiresAt))}.</p><p>If you did not request this, you can ignore this message.</p></div>";
    }

    private static string BuildDisplayName(string email)
        => string.IsNullOrWhiteSpace(email) ? "there" : email.Split('@', 2)[0];

    private static bool FixedTimeHexEquals(string a, string b)
    {
        if (a is null || b is null || a.Length != b.Length)
        {
            return false;
        }
        var aBytes = Encoding.ASCII.GetBytes(a);
        var bBytes = Encoding.ASCII.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(aBytes, bBytes);
    }
}

using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services.Otp;

namespace OetLearner.Api.Services;

// Only registered in a disposable development container with a per-run fixture mount.
internal sealed class QaMailbox : IEmailSender, IOtpDeliveryOrchestrator
{
    internal const string FixturePath = "/run/fixtures/password";

    public static async Task PrepareAccountsAsync(LearnerDbContext db, CancellationToken ct)
    {
        if (db.Database.GetDbConnection().Database != "oet_qa") throw new InvalidOperationException("Invalid fixture database.");
        var password = (await File.ReadAllTextAsync(FixturePath, ct)).Trim();
        if (password.Length < 32) throw new InvalidOperationException("Missing disposable password.");
        var hasher = PasswordHasherPolicy.CreateHasher<ApplicationUserAccount>();
        var accounts = await db.ApplicationUserAccounts.Where(a => a.Id == SeedData.AdminAuthAccountId ||
            a.Id == SeedData.LearnerAuthAccountId || a.Id == SeedData.ExpertAuthAccountId).ToListAsync(ct);
        foreach (var account in accounts)
        {
            account.EmailVerifiedAt = DateTimeOffset.UtcNow;
            account.PasswordHash = hasher.HashPassword(account, password);
        }
        await db.SaveChangesAsync(ct);

        // Only the disposable database has this fixture mount. Decisions here never reach a live worker.
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO owner_qa(id,source,title,instructions,area,author)
            SELECT gen_random_uuid(),'fixture-' || n,'Sample request ' || n,'Open a practice paper and check the timer.',
                CASE WHEN n <= 3 THEN 'Reading' ELSE 'Listening' END,'Sample'
            FROM generate_series(1,6) AS sample(n) ON CONFLICT (source) DO NOTHING;
            INSERT INTO owner_qa(id,source,title,instructions,area,author,state,decided,ended,progress)
            VALUES (gen_random_uuid(),'fixture-history','Sample cancelled request','Check the writing timer.',
                'Writing','Sample','cancelled',now(),now(),'Cancelled by owner')
            ON CONFLICT (source) DO NOTHING;
            """, ct);
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var code = Regex.Match(message.TextBody, @"\b\d{6}\b");
        if (code.Success) await File.WriteAllTextAsync("/run/mailbox/code", code.Value, cancellationToken);
    }

    // Route SMS challenges to the app's normal email fallback and private inbox.
    public Task<OtpSmsDeliveryResult> TrySendFirebaseSmsAsync(ApplicationUserAccount account, string purpose,
        string? recaptchaToken, CancellationToken cancellationToken = default)
        => Task.FromResult(new OtpSmsDeliveryResult(true, false, null, null));
}

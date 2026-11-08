using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.EmailCampaigns;

public sealed record EmailCampaignPerson(string AccountId, string Email, string NormalizedEmail);

public sealed record EmailCampaignAudienceCounts(int Eligible, int OptedInEligible, int PreviouslyTargeted, int Remaining);

/// <summary>What the provider's plan still allows, worked out from the figure the owner read off the provider's dashboard.</summary>
public sealed record EmailCampaignCapacity(
    string Provider,
    int Entered,
    string? AsOf,
    string? RenewsOn,
    int SentSince,
    int Queued,
    int Reserve,
    int Available,
    bool Ready,
    string? Problem);

/// <summary>
/// Who a campaign may reach. The channel rules are the ones every notification follows (the person's own email switch, any active
/// global, marketing or non-auth suppression, a revoked consent), reused from <see cref="NotificationCampaignService"/> so there is one
/// definition of "may be emailed". On top of that: a verified address, learners unless the segment names other roles, and, for the
/// opted-in audience, the marketing box ticked at sign-up. The same rules are re-applied to every message at the moment it is sent.
/// </summary>
public sealed class EmailCampaignAudience(LearnerDbContext db, TimeProvider clock)
{
    private NotificationCampaignService Notifications
        => new(db, clock, NullLogger<NotificationCampaignService>.Instance);

    /// <summary>Accounts that may receive this audience's email right now.</summary>
    public async Task<IQueryable<ApplicationUserAccount>> EligibleAsync(string? segmentJson, string audienceMode, bool learnersByDefault, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var service = Notifications;
        var audience = await service.ResolveAudienceAsync(segmentJson ?? "{}", ct);
        var ids = service.BuildAudienceQuery(NotificationChannel.Email, audience, now);

        // An unverified or obviously malformed address is never a recipient: it can only bounce and hurt the sender reputation.
        var accounts = db.ApplicationUserAccounts.AsNoTracking()
            .Where(account => account.EmailVerifiedAt != null && account.Email.Contains("@") && !account.Email.Contains(" ") && ids.Contains(account.Id));
        if (learnersByDefault && audience.Segment.Roles.Count == 0)
        {
            accounts = accounts.Where(account => account.Role == ApplicationUserRoles.Learner);
        }

        // Anything that is not exactly "all registered" takes the narrower opted-in rule, so a mistyped mode can never widen an audience.
        if (!string.Equals(audienceMode, EmailCampaignAudienceModes.AllRegistered, StringComparison.OrdinalIgnoreCase))
        {
            accounts = accounts.Where(account => db.LearnerRegistrationProfiles.Any(profile =>
                profile.ApplicationUserAccountId == account.Id && profile.MarketingOptIn));
        }

        return accounts;
    }

    private IQueryable<string> Targeted(string campaignId)
        => db.EmailCampaignRecipients.AsNoTracking()
            .Where(recipient => recipient.CampaignId == campaignId && recipient.Status != EmailCampaignRecipientStatuses.Cancelled)
            .Select(recipient => recipient.NormalizedEmail);

    public async Task<EmailCampaignAudienceCounts> CountsAsync(EmailCampaign campaign, CancellationToken ct)
    {
        var eligible = await EligibleAsync(campaign.SegmentJson, campaign.AudienceMode, true, ct);
        var optedIn = await EligibleAsync(campaign.SegmentJson, EmailCampaignAudienceModes.OptedIn, true, ct);
        var targeted = Targeted(campaign.Id);

        var eligibleCount = await eligible.CountAsync(ct);
        var remaining = await eligible.CountAsync(account => !targeted.Contains(account.NormalizedEmail), ct);
        var optedInCount = await optedIn.CountAsync(ct);
        return new EmailCampaignAudienceCounts(eligibleCount, optedInCount, eligibleCount - remaining, remaining);
    }

    /// <summary>
    /// The next people who have not been targeted by this campaign, oldest account first so the order is stable between rounds
    /// (round 1 gets 1-100, round 2 gets 101-300 ...). One person per address. <paramref name="size"/> null = all remaining.
    /// </summary>
    public async Task<IReadOnlyList<EmailCampaignPerson>> SelectNextAsync(EmailCampaign campaign, int? size, CancellationToken ct)
    {
        var eligible = await EligibleAsync(campaign.SegmentJson, campaign.AudienceMode, true, ct);
        var targeted = Targeted(campaign.Id);
        var cap = Math.Min(size ?? int.MaxValue, Tunables.EmailCampaignMaxRoundSize.Value);

        var rows = await eligible
            .Where(account => !targeted.Contains(account.NormalizedEmail))
            .OrderBy(account => account.CreatedAt).ThenBy(account => account.Id)
            .Select(account => new EmailCampaignPerson(account.Id, account.Email, account.NormalizedEmail))
            .Take((int)Math.Min(int.MaxValue, (long)cap + 200)) // a little slack for addresses the strict check below leaves out
            .ToListAsync(ct);
        return rows.Where(person => IsSendableAddress(person.Email)).DistinctBy(person => person.NormalizedEmail).Take(cap).ToList();
    }

    /// <summary>Strict check of the address syntax the mail library will accept, so a malformed address is left out instead of failing mid-send.</summary>
    internal static bool IsSendableAddress(string? email)
        => !string.IsNullOrWhiteSpace(email) && MailboxAddress.TryParse(email.Trim(), out var mailbox) && mailbox.Address.Contains('@');

    /// <summary>People a resend would repeat, still filtered by today's suppression and opt-out rules.</summary>
    public async Task<IReadOnlyList<EmailCampaignPerson>> SelectResendAsync(
        EmailCampaign campaign, string scope, string? roundId, CancellationToken ct)
    {
        // The people of an earlier round are repeated whatever the segment says today, but never past an unsubscribe or a suppression.
        var eligible = await EligibleAsync("{}", campaign.AudienceMode, false, ct);

        var prior = db.EmailCampaignRecipients.AsNoTracking()
            .Where(recipient => recipient.CampaignId == campaign.Id && recipient.Status != EmailCampaignRecipientStatuses.Cancelled);
        if (scope == EmailCampaignResendScopes.Round)
        {
            prior = prior.Where(recipient => recipient.RoundId == roundId);
        }
        else if (scope == EmailCampaignResendScopes.Failed)
        {
            prior = prior.Where(recipient => recipient.Status == EmailCampaignRecipientStatuses.Failed
                && !db.EmailCampaignRecipients.Any(other => other.CampaignId == campaign.Id
                    && other.NormalizedEmail == recipient.NormalizedEmail
                    && (other.Status == EmailCampaignRecipientStatuses.Sent || other.Status == EmailCampaignRecipientStatuses.Delivered)));
        }

        var accountIds = prior.Select(recipient => recipient.AccountId);
        var rows = await eligible
            .Where(account => accountIds.Contains(account.Id))
            .OrderBy(account => account.CreatedAt).ThenBy(account => account.Id)
            .Select(account => new EmailCampaignPerson(account.Id, account.Email, account.NormalizedEmail))
            .ToListAsync(ct);
        return rows.Where(person => IsSendableAddress(person.Email)).DistinctBy(person => person.NormalizedEmail)
            .Take(Tunables.EmailCampaignMaxRoundSize.Value).ToList();
    }

    /// <summary>Of these accounts, the ones that may still be emailed at this moment (checked again for every message just before it is sent).</summary>
    public async Task<HashSet<string>> StillDeliverableAsync(IReadOnlyCollection<string> accountIds, string audienceMode, CancellationToken ct)
    {
        if (accountIds.Count == 0) return [];
        var eligible = await EligibleAsync("{}", audienceMode, false, ct);
        var ids = accountIds.ToList();
        var allowed = await eligible.Where(account => ids.Contains(account.Id)).Select(account => account.Id).ToListAsync(ct);
        return allowed.ToHashSet(StringComparer.Ordinal);
    }

    // ── Provider capacity ─────────────────────────────────────────────────────

    public async Task<EmailCampaignCapacity> CapacityAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var entered = Tunables.EmailCampaignCapacityRemaining.Value;
        var reserve = Tunables.EmailCampaignCapacityReserve.Value;
        var asOfText = Tunables.EmailCampaignCapacityAsOf.Value.Trim();
        var renewsText = Tunables.EmailCampaignCapacityRenewsOn.Value.Trim();
        var provider = Tunables.EmailCampaignProviderLabel.Value.Trim();

        var asOfKnown = DateOnly.TryParseExact(asOfText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asOf);
        var renewsKnown = DateOnly.TryParseExact(renewsText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var renews);

        string? problem = null;
        var sentSince = 0;
        if (!asOfKnown)
        {
            problem = "Enter the date you read the provider's remaining email allowance (Admin > Settings > All backend tunables > Email campaigns).";
        }
        else
        {
            var since = new DateTimeOffset(asOf.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            sentSince = await db.EmailCampaignRecipients.AsNoTracking().CountAsync(recipient => recipient.SentAt != null && recipient.SentAt >= since, ct);
            if (renewsKnown && DateOnly.FromDateTime(now.UtcDateTime) >= renews)
            {
                problem = $"The provider's allowance renewed on {renews:d MMM yyyy}. Enter the new remaining figure and dates before sending.";
            }
        }

        var queued = await db.EmailCampaignRecipients.AsNoTracking().CountAsync(recipient =>
            recipient.Status == EmailCampaignRecipientStatuses.Queued || recipient.Status == EmailCampaignRecipientStatuses.Sending, ct);
        var available = Math.Max(0, entered - sentSince - queued - reserve);
        return new EmailCampaignCapacity(
            provider, entered, asOfKnown ? asOfText : null, renewsKnown ? renewsText : null, sentSince, queued, reserve, available, problem is null, problem);
    }
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public interface INotificationCampaignService
{
    Task<NotificationCampaign> CreateAsync(string adminId, CreateCampaignRequest request, CancellationToken ct);
    Task<NotificationCampaign> UpdateAsync(string adminId, Guid campaignId, UpdateCampaignRequest request, CancellationToken ct);
    Task<NotificationCampaign?> GetAsync(Guid campaignId, CancellationToken ct);
    Task<CampaignListResponse> ListAsync(int page, int pageSize, NotificationCampaignStatus? status, CancellationToken ct);
    Task<NotificationCampaign> ApproveAsync(string adminId, Guid campaignId, CancellationToken ct);
    Task CancelAsync(string adminId, Guid campaignId, CancellationToken ct);
    Task<int> EvaluateSegmentAsync(Guid campaignId, CancellationToken ct);
    Task<int> PreviewAudienceAsync(string? channel, string? segmentJson, CancellationToken ct);
    Task<CampaignSendResult> SendAsync(Guid campaignId, CancellationToken ct);
}

public sealed class NotificationCampaignService(
    LearnerDbContext db,
    TimeProvider clock,
    ILogger<NotificationCampaignService> logger) : INotificationCampaignService
{
    internal static int RecipientBatchSize => OetLearner.Api.Services.TunableConfig.Tunables.NotifyCampaignRecipientBatch.Value;

    public async Task<NotificationCampaign> CreateAsync(string adminId, CreateCampaignRequest request, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Body);

        var channel = ParseChannel(request.Channel);
        var segmentJson = request.SegmentJson ?? "{}";
        await ResolveAudienceAsync(segmentJson, ct);

        var now = clock.GetUtcNow();
        var campaign = new NotificationCampaign
        {
            Id = Guid.NewGuid(),
            Name = request.Name,
            Subject = request.Subject,
            Body = request.Body,
            HtmlBody = request.HtmlBody,
            Channel = channel ?? NotificationChannel.Email,
            Status = NotificationCampaignStatus.Draft,
            SegmentJson = segmentJson,
            ScheduledAt = request.ScheduledAt,
            VariantLabel = request.VariantLabel,
            ParentCampaignId = request.ParentCampaignId,
            CreatedByAdminId = adminId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.NotificationCampaigns.Add(campaign);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Campaign {CampaignId} created by admin {AdminId}", campaign.Id, adminId);
        return campaign;
    }

    public async Task<NotificationCampaign> UpdateAsync(string adminId, Guid campaignId, UpdateCampaignRequest request, CancellationToken ct)
    {
        var campaign = await db.NotificationCampaigns.FindAsync([campaignId], ct)
            ?? throw new InvalidOperationException("Campaign not found.");

        if (campaign.Status is not (NotificationCampaignStatus.Draft or NotificationCampaignStatus.Scheduled))
            throw new InvalidOperationException($"Cannot edit campaign in {campaign.Status} status.");

        var channel = ParseChannel(request.Channel);
        if (request.SegmentJson is not null)
        {
            await ResolveAudienceAsync(request.SegmentJson, ct);
        }

        var now = clock.GetUtcNow();
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        if (transaction is not null)
        {
            var editable = await db.NotificationCampaigns
                .Where(c => c.Id == campaignId
                    && (c.Status == NotificationCampaignStatus.Draft
                        || c.Status == NotificationCampaignStatus.Scheduled))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(c => c.UpdatedAt, now),
                    ct);

            if (editable == 0)
            {
                await db.Entry(campaign).ReloadAsync(ct);
                throw new InvalidOperationException($"Cannot edit campaign in {campaign.Status} status.");
            }

            await db.Entry(campaign).ReloadAsync(ct);
        }

        if (request.Name is not null) campaign.Name = request.Name;
        if (request.Subject is not null) campaign.Subject = request.Subject;
        if (request.Body is not null) campaign.Body = request.Body;
        if (request.HtmlBody is not null) campaign.HtmlBody = request.HtmlBody;
        if (request.SegmentJson is not null) campaign.SegmentJson = request.SegmentJson;
        if (request.ScheduledAt.HasValue) campaign.ScheduledAt = request.ScheduledAt.Value;
        if (channel.HasValue) campaign.Channel = channel.Value;
        campaign.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return campaign;
    }

    public async Task<NotificationCampaign?> GetAsync(Guid campaignId, CancellationToken ct)
    {
        return await db.NotificationCampaigns
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == campaignId, ct);
    }

    public async Task<CampaignListResponse> ListAsync(int page, int pageSize, NotificationCampaignStatus? status, CancellationToken ct)
    {
        var query = db.NotificationCampaigns.AsNoTracking().AsQueryable();
        if (status.HasValue) query = query.Where(c => c.Status == status.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(c => c.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new CampaignListResponse(total, items);
    }

    public async Task<NotificationCampaign> ApproveAsync(string adminId, Guid campaignId, CancellationToken ct)
    {
        var campaign = await db.NotificationCampaigns.FindAsync([campaignId], ct)
            ?? throw new InvalidOperationException("Campaign not found.");

        if (campaign.Status != NotificationCampaignStatus.Draft)
            throw new InvalidOperationException($"Only draft campaigns can be approved (current: {campaign.Status}).");

        var now = clock.GetUtcNow();
        campaign.ApprovedByAdminId = adminId;
        campaign.ApprovedAt = now;
        campaign.Status = campaign.ScheduledAt.HasValue
            ? NotificationCampaignStatus.Scheduled
            : NotificationCampaignStatus.Sending;
        campaign.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Campaign {CampaignId} approved by {AdminId}", campaignId, adminId);
        return campaign;
    }

    public async Task CancelAsync(string adminId, Guid campaignId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        if (db.Database.IsRelational())
        {
            var cancelled = await db.NotificationCampaigns
                .Where(c => c.Id == campaignId
                    && c.Status != NotificationCampaignStatus.Sent
                    && c.Status != NotificationCampaignStatus.Cancelled)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(c => c.Status, NotificationCampaignStatus.Cancelled)
                        .SetProperty(c => c.UpdatedAt, now),
                    ct);

            if (cancelled == 0)
            {
                var current = await db.NotificationCampaigns
                    .AsNoTracking()
                    .Where(c => c.Id == campaignId)
                    .Select(c => new { c.Status })
                    .SingleOrDefaultAsync(ct)
                    ?? throw new InvalidOperationException("Campaign not found.");

                throw new InvalidOperationException(
                    $"Cannot cancel campaign in {current.Status} status.");
            }
        }
        else
        {
            var campaign = await db.NotificationCampaigns.FindAsync([campaignId], ct)
                ?? throw new InvalidOperationException("Campaign not found.");

            if (campaign.Status is NotificationCampaignStatus.Sent or NotificationCampaignStatus.Cancelled)
                throw new InvalidOperationException($"Cannot cancel campaign in {campaign.Status} status.");

            campaign.Status = NotificationCampaignStatus.Cancelled;
            campaign.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("Campaign {CampaignId} cancelled by {AdminId}", campaignId, adminId);
    }

    public async Task<int> EvaluateSegmentAsync(Guid campaignId, CancellationToken ct)
    {
        var campaign = await db.NotificationCampaigns.FindAsync([campaignId], ct)
            ?? throw new InvalidOperationException("Campaign not found.");

        var now = clock.GetUtcNow();
        var audience = await ResolveAudienceAsync(campaign.SegmentJson, ct);
        var count = await BuildAudienceQuery(campaign.Channel, audience, now).CountAsync(ct);

        campaign.RecipientCount = count;
        campaign.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return count;
    }

    public async Task<int> PreviewAudienceAsync(string? channel, string? segmentJson, CancellationToken ct)
    {
        var parsedChannel = ParseChannel(channel) ?? NotificationChannel.Email;
        var audience = await ResolveAudienceAsync(segmentJson ?? "{}", ct);
        return await BuildAudienceQuery(parsedChannel, audience, clock.GetUtcNow()).CountAsync(ct);
    }

    internal sealed record CampaignAudience(NotificationCampaignSegment Segment, List<string> PlanKeys);

    /// <summary>Parses a saved segment and checks its professions and plans exist, so a typing error is refused and not read as nobody.</summary>
    internal async Task<CampaignAudience> ResolveAudienceAsync(string? segmentJson, CancellationToken ct)
    {
        var segment = NotificationCampaignSegment.Parse(segmentJson);

        var professions = segment.Professions;
        if (professions.Count > 0)
        {
            var knownProfessions = await db.Professions
                .AsNoTracking()
                .Where(profession => professions.Contains(profession.Id))
                .Select(profession => profession.Id)
                .ToListAsync(ct);
            var unknownProfessions = professions.Except(knownProfessions).ToList();
            if (unknownProfessions.Count > 0)
            {
                throw NotificationCampaignSegment.Invalid($"Unknown profession: {string.Join(", ", unknownProfessions)}.");
            }
        }

        var plans = segment.Plans;
        var planKeys = new List<string>();
        if (plans.Count > 0)
        {
            var knownPlans = await db.BillingPlans
                .AsNoTracking()
                .Where(plan => plans.Contains(plan.Code) || plans.Contains(plan.Id))
                .Select(plan => new { plan.Id, plan.Code })
                .ToListAsync(ct);
            var unknownPlans = plans
                .Where(value => !knownPlans.Any(plan => plan.Id == value || plan.Code == value))
                .ToList();
            if (unknownPlans.Count > 0)
            {
                throw NotificationCampaignSegment.Invalid($"Unknown plan: {string.Join(", ", unknownPlans)}.");
            }

            // A subscription row stores the plan code on most rows and the plan id on a few, so match either.
            planKeys = knownPlans.SelectMany(plan => new[] { plan.Id, plan.Code }).Distinct().ToList();
        }

        return new CampaignAudience(segment, planKeys);
    }

    /// <summary>
    /// The one definition of who a campaign reaches: the preview count and the recipient rows both come from here. The channel
    /// rules are the ones every other notification follows (NotificationService.ResolveChannelComplianceAsync), read for a
    /// promotional message: the person's own channel switch, any active global, marketing or non-auth suppression, a revoked
    /// consent, and a granted consent on the channels that need one.
    /// </summary>
    internal IQueryable<string> BuildAudienceQuery(NotificationChannel channel, CampaignAudience audience, DateTimeOffset now)
    {
        var roles = audience.Segment.Roles;
        var professions = audience.Segment.Professions;
        var planKeys = audience.PlanKeys;

        // A plan on its own means the people who hold it now, not everyone who ever did.
        var statuses = audience.Segment.SubscriptionStatuses.Count == 0 && planKeys.Count > 0
            ? new List<SubscriptionStatus> { SubscriptionStatus.Active }
            : audience.Segment.SubscriptionStatuses;

        var accounts = db.ApplicationUserAccounts
            .AsNoTracking()
            .Where(account => account.DeletedAt == null
                && !db.Users.Any(user => user.AuthAccountId == account.Id && user.AccountStatus != "active"));

        if (roles.Count > 0)
        {
            accounts = accounts.Where(account => roles.Contains(account.Role));
        }

        if (professions.Count > 0)
        {
            accounts = accounts.Where(account => db.Users.Any(user =>
                user.AuthAccountId == account.Id
                && user.ActiveProfessionId != null
                && professions.Contains(user.ActiveProfessionId)));
        }

        if (statuses.Count > 0)
        {
            var wantsExpired = statuses.Contains(SubscriptionStatus.Expired);

            // Same reading as the admin billing pages (AdminService.NormalizeSubscriptionStatus): a row past its expiry counts
            // as expired whatever its stored status, unless frozen. Draft rows and the hidden add-on container are never counted.
            var subscriptions = db.Subscriptions
                .AsNoTracking()
                .Where(subscription => subscription.Status != SubscriptionStatus.Draft
                    && subscription.PlanId != Subscription.StandaloneAddonPlanId
                    && ((subscription.Status != SubscriptionStatus.Expired
                            && statuses.Contains(subscription.Status)
                            && (subscription.Status == SubscriptionStatus.Frozen
                                || subscription.ExpiresAt == null
                                || subscription.ExpiresAt > now))
                        || (wantsExpired
                            && (subscription.Status == SubscriptionStatus.Expired
                                || (subscription.Status != SubscriptionStatus.Frozen
                                    && subscription.ExpiresAt != null
                                    && subscription.ExpiresAt <= now)))));

            if (planKeys.Count > 0)
            {
                subscriptions = subscriptions.Where(subscription => planKeys.Contains(subscription.PlanId));
            }

            accounts = accounts.Where(account => db.Users.Any(user =>
                user.AuthAccountId == account.Id
                && subscriptions.Any(subscription => subscription.UserId == user.Id)));
        }

        accounts = channel switch
        {
            NotificationChannel.InApp => accounts.Where(account => !db.NotificationPreferences.Any(preference =>
                preference.AuthAccountId == account.Id && !preference.GlobalInAppEnabled)),
            NotificationChannel.Email => accounts.Where(account => !db.NotificationPreferences.Any(preference =>
                preference.AuthAccountId == account.Id && !preference.GlobalEmailEnabled)),
            NotificationChannel.Push => accounts.Where(account => !db.NotificationPreferences.Any(preference =>
                preference.AuthAccountId == account.Id && !preference.GlobalPushEnabled)),
            _ => accounts,
        };

        if (channel != NotificationChannel.InApp)
        {
            accounts = accounts.Where(account => !db.NotificationSuppressions.Any(suppression =>
                suppression.AuthAccountId == account.Id
                && suppression.Channel == channel
                && suppression.IsActive
                && (suppression.StartsAt == null || suppression.StartsAt <= now)
                && (suppression.ExpiresAt == null || suppression.ExpiresAt > now)
                && (suppression.EventKey == null
                    || suppression.EventKey == EmailLanes.MarketingSuppressionEventKey
                    || suppression.EventKey == EmailLanes.NonAuthSuppressionEventKey)));

            accounts = accounts.Where(account => !db.NotificationConsents.Any(consent =>
                consent.AuthAccountId == account.Id
                && consent.Channel == channel
                && consent.Category == "global"
                && !consent.IsGranted));
        }

        if (channel is NotificationChannel.Sms or NotificationChannel.WhatsApp)
        {
            accounts = accounts.Where(account => db.NotificationConsents.Any(consent =>
                consent.AuthAccountId == account.Id
                && consent.Channel == channel
                && consent.Category == "global"
                && consent.IsGranted));
        }

        return accounts.Select(account => account.Id);
    }

    private static NotificationChannel? ParseChannel(string? channel)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return null;
        }

        var name = Enum.GetNames<NotificationChannel>().FirstOrDefault(candidate =>
            string.Equals(candidate, channel.Trim(), StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            throw ApiException.Validation(
                "campaign_channel_invalid",
                "Channel must be email, inApp, push, sms or whatsApp.",
                [new ApiFieldError("channel", "invalid", "Channel must be email, inApp, push, sms or whatsApp.")]);
        }

        return Enum.Parse<NotificationChannel>(name);
    }

    public async Task<CampaignSendResult> SendAsync(Guid campaignId, CancellationToken ct)
    {
        var campaign = await db.NotificationCampaigns.FindAsync([campaignId], ct)
            ?? throw new InvalidOperationException("Campaign not found.");

        if (campaign.Status is not (NotificationCampaignStatus.Sending or NotificationCampaignStatus.Scheduled))
            throw new InvalidOperationException($"Campaign must be approved before sending (current: {campaign.Status}).");

        var now = clock.GetUtcNow();
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        if (transaction is not null)
        {
            // Claim while holding the row lock through recipient insertion. A
            // concurrent sender re-evaluates this predicate after the winner
            // commits and cannot create duplicate recipient audit rows.
            var claimed = await db.NotificationCampaigns
                .Where(c => c.Id == campaignId
                    && (c.Status == NotificationCampaignStatus.Sending
                        || c.Status == NotificationCampaignStatus.Scheduled))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(c => c.Status, NotificationCampaignStatus.Sending)
                        .SetProperty(c => c.UpdatedAt, now),
                    ct);

            if (claimed == 0)
            {
                await db.Entry(campaign).ReloadAsync(ct);
                throw new InvalidOperationException(
                    $"Campaign must be approved before sending (current: {campaign.Status}).");
            }

            // The pre-claim read was only for the friendly status error. Reload
            // under the held claim lock so segmentation uses the latest channel.
            await db.Entry(campaign).ReloadAsync(ct);
        }
        else
        {
            campaign.Status = NotificationCampaignStatus.Sending;
            campaign.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        // Keep recipient materialization bounded. The transaction makes a failed
        // multi-batch attempt retryable without leaving a partial recipient audit.
        var recipientCount = 0;
        string? cursor = null;

        try
        {
            // Read under the claim, so a segment that cannot be understood rolls the claim back and sends to nobody.
            var audience = await ResolveAudienceAsync(campaign.SegmentJson, ct);

            while (true)
            {
                var recipientQuery = BuildAudienceQuery(campaign.Channel, audience, now);

                if (cursor is not null)
                {
                    recipientQuery = recipientQuery.Where(userId => userId.CompareTo(cursor) > 0);
                }

                var recipientIds = await recipientQuery
                    .OrderBy(userId => userId)
                    .Take(RecipientBatchSize)
                    .ToListAsync(ct);

                if (recipientIds.Count == 0)
                {
                    break;
                }

                var recipientRows = recipientIds.Select(userId => new NotificationCampaignRecipient
                {
                    Id = Guid.NewGuid(),
                    CampaignId = campaignId,
                    RecipientUserId = userId,
                    RecipientEmail = "", // No delivery step reads these rows yet: nothing is sent from them.
                    DeliveryStatus = NotificationDeliveryStatus.Pending,
                    CreatedAt = now,
                }).ToList();

                db.NotificationCampaignRecipients.AddRange(recipientRows);
                await db.SaveChangesAsync(ct);

                foreach (var recipientRow in recipientRows)
                {
                    db.Entry(recipientRow).State = EntityState.Detached;
                }

                recipientCount += recipientRows.Count;
                cursor = recipientIds[^1];
            }

            campaign.RecipientCount = recipientCount;
            campaign.SentAt = now;
            campaign.Status = NotificationCampaignStatus.Sent;
            campaign.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }
        }
        catch (Exception sendError)
        {
            if (transaction is not null)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception rollbackError)
                {
                    logger.LogWarning(
                        rollbackError,
                        "Campaign {CampaignId} rollback failed after send error {ErrorType}",
                        campaignId,
                        sendError.GetType().Name);
                }
            }

            foreach (var entry in db.ChangeTracker.Entries<NotificationCampaignRecipient>().ToList())
            {
                entry.State = EntityState.Detached;
            }

            // Do not leave a rolled-back Sent value cached in this context: a
            // caller may safely retry the same service instance after failure.
            foreach (var entry in db.ChangeTracker
                .Entries<NotificationCampaign>()
                .Where(entry => entry.Entity.Id == campaignId)
                .ToList())
            {
                entry.State = EntityState.Detached;
            }

            throw;
        }

        logger.LogInformation("Campaign {CampaignId} sent to {Count} recipients", campaignId, recipientCount);
        return new CampaignSendResult(recipientCount, 0);
    }
}

// ─── Contracts ───────────────────────────────────────────────────────────────
public record CreateCampaignRequest(
    string Name,
    string Subject,
    string Body,
    string? HtmlBody = null,
    string? Channel = null,
    string? SegmentJson = null,
    DateTimeOffset? ScheduledAt = null,
    string? VariantLabel = null,
    Guid? ParentCampaignId = null);

public record UpdateCampaignRequest(
    string? Name = null,
    string? Subject = null,
    string? Body = null,
    string? HtmlBody = null,
    string? SegmentJson = null,
    DateTimeOffset? ScheduledAt = null,
    string? Channel = null);

public record PreviewCampaignAudienceRequest(string? Channel = null, string? SegmentJson = null);

public record CampaignListResponse(int Total, List<NotificationCampaign> Items);
public record CampaignSendResult(int Delivered, int Failed);

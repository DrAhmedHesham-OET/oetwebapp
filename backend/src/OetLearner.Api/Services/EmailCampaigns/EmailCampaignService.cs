using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.EmailCampaigns;

/// <summary>
/// Admin &gt; Email Campaigns (owner handover V4.0). Writing, previewing, testing, planning and approving send rounds. Nothing here is
/// specific to one season or offer: the subject matter, poster, wording, coupon, button and audience are all data on the campaign.
/// </summary>
public sealed class EmailCampaignService(
    LearnerDbContext db,
    TimeProvider clock,
    EmailCampaignLinks links,
    EmailCampaignAudience audience,
    IFileStorage storage,
    IEmailSender emailSender,
    IRuntimeSettingsProvider runtimeSettings,
    ILogger<EmailCampaignService> logger)
{
    private const int MaxBodyLength = 20000;
    private const string AuditType = "EmailCampaign";

    // ── Reads ────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<EmailCampaignListItem>> ListAsync(bool templatesOnly, CancellationToken ct)
    {
        var query = db.EmailCampaigns.AsNoTracking().AsQueryable();
        if (templatesOnly) query = query.Where(campaign => campaign.IsTemplate);
        var campaigns = await query.OrderByDescending(campaign => campaign.UpdatedAt).Take(500).ToListAsync(ct);
        var ids = campaigns.Select(campaign => campaign.Id).ToList();

        var totals = await TotalsAsync(db.EmailCampaignRecipients.AsNoTracking().Where(recipient => ids.Contains(recipient.CampaignId)), recipient => recipient.CampaignId, ct);
        var rounds = await db.EmailCampaignRounds.AsNoTracking().Where(round => ids.Contains(round.CampaignId)).ToListAsync(ct);
        var byCampaign = rounds.ToLookup(round => round.CampaignId);

        return campaigns.Select(campaign =>
        {
            var own = byCampaign[campaign.Id].ToList();
            return new EmailCampaignListItem(
                campaign.Id, campaign.Name, campaign.Subject, campaign.IsTemplate, StatusOf(own), campaign.ContentVersion, own.Count,
                totals.GetValueOrDefault(campaign.Id) ?? EmptyTotals, campaign.UpdatedAt,
                own.Count == 0 ? null : own.Max(round => round.StartedAt ?? round.ScheduledAt ?? round.ApprovedAt),
                campaign.CreatedByAdminName);
        }).ToList();
    }

    public async Task<EmailCampaignDetail> DetailAsync(string id, CancellationToken ct)
    {
        var campaign = await RequireAsync(id, ct);
        var rounds = await db.EmailCampaignRounds.AsNoTracking().Where(round => round.CampaignId == id).OrderBy(round => round.Number).ToListAsync(ct);
        var roundTotals = await TotalsAsync(db.EmailCampaignRecipients.AsNoTracking().Where(recipient => recipient.CampaignId == id), recipient => recipient.RoundId, ct);
        var campaignTotals = await TotalsAsync(db.EmailCampaignRecipients.AsNoTracking().Where(recipient => recipient.CampaignId == id), recipient => recipient.CampaignId, ct);
        var issues = await ValidateAsync(campaign, clock.GetUtcNow(), probeLinks: false, ct);

        return new EmailCampaignDetail(
            ToView(campaign, StatusOf(rounds)),
            rounds.Select(round => ToRoundView(round, roundTotals.GetValueOrDefault(round.Id) ?? EmptyTotals)).ToList(),
            campaignTotals.GetValueOrDefault(id) ?? EmptyTotals,
            issues);
    }

    public async Task<EmailCampaignRecipientPage> RecipientsAsync(string id, string? roundId, string? status, int page, int pageSize, CancellationToken ct)
    {
        await RequireAsync(id, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 200);
        var query = db.EmailCampaignRecipients.AsNoTracking().Where(recipient => recipient.CampaignId == id);
        if (!string.IsNullOrWhiteSpace(roundId)) query = query.Where(recipient => recipient.RoundId == roundId);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(recipient => recipient.Status == status);

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(recipient => recipient.CreatedAt).ThenBy(recipient => recipient.Email)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var roundNumbers = await db.EmailCampaignRounds.AsNoTracking().Where(round => round.CampaignId == id)
            .ToDictionaryAsync(round => round.Id, round => round.Number, ct);

        return new EmailCampaignRecipientPage(total, page, pageSize, rows.Select(row => new EmailCampaignRecipientRow(
            row.Id, row.RoundId, roundNumbers.GetValueOrDefault(row.RoundId), row.Email, row.Status, row.ErrorCode, row.ErrorMessage,
            row.SentAt, row.DeliveredAt, row.ClickedAt, row.UnsubscribedAt, row.Attempts)).ToList());
    }

    public async Task<IReadOnlyList<EmailCampaignCouponOption>> CouponOptionsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var coupons = await db.BillingCoupons.AsNoTracking().OrderByDescending(coupon => coupon.CreatedAt).Take(300).ToListAsync(ct);
        return coupons
            .Select(coupon =>
            {
                var terms = CouponTerms.From(coupon);
                return new EmailCampaignCouponOption(
                    coupon.Id, coupon.Code, coupon.Name, CouponRules.DescribeOffer(terms),
                    CouponRules.EffectiveStatus(terms, coupon.RedemptionCount, now),
                    terms.AppliesToAll ? "All packages" : $"{terms.PlanCodes.Count + terms.AddOnCodes.Count} selected products",
                    coupon.StartsAt, coupon.EndsAt);
            })
            .Where(option => option.EffectiveStatus is CouponStatusNames.Active or CouponStatusNames.Scheduled)
            .ToList();
    }

    public async Task<EmailCampaignReadiness> ReadinessAsync(CancellationToken ct)
    {
        var email = (await runtimeSettings.GetAsync(ct)).Email;
        var (address, name) = EmailLanes.ResolveSender(email.ToSnapshot(), EmailLane.Marketing);
        var configured = (email.SmtpEnabled && !string.IsNullOrWhiteSpace(email.SmtpHost))
                         || (email.BrevoEnabled && !string.IsNullOrWhiteSpace(email.BrevoApiKey));
        return new EmailCampaignReadiness(
            Tunables.EmailCampaignSendingEnabled.Value, configured, links.PublicAddressesConfigured,
            name ?? string.Empty, address ?? string.Empty, Tunables.EmailCampaignReplyTo.Value.Trim(), Tunables.EmailCampaignSupportEmail.Value.Trim(),
            Tunables.EmailCampaignBrandName.Value.Trim(), NullIfBlank(Tunables.EmailCampaignFooterCredit.Value),
            await audience.CapacityAsync(ct), Tunables.EmailCampaignDefaultAudience.Value, Tunables.EmailCampaignSendsPerMinute.Value,
            Tunables.EmailCampaignImageMaxKb.Value, "/admin/settings/tunables");
    }

    // ── Create, edit, copy, delete ───────────────────────────────────────────

    public async Task<EmailCampaignView> CreateAsync(EmailCampaignAdmin admin, EmailCampaignInput input, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var campaign = new EmailCampaign
        {
            Id = EmailCampaignLinks.NewCampaignId(),
            Name = "Untitled campaign",
            Subject = string.Empty,
            AudienceMode = Tunables.EmailCampaignDefaultAudience.Value.Trim().ToLowerInvariant(),
            CreatedByAdminId = admin.Id,
            CreatedByAdminName = admin.Name,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await ApplyAsync(campaign, input, ct);
        db.EmailCampaigns.Add(campaign);
        Audit(admin, "email_campaign.created", campaign.Id, new { campaign.Name });
        await db.SaveChangesAsync(ct);
        return ToView(campaign, "draft");
    }

    public async Task<EmailCampaignView> UpdateAsync(EmailCampaignAdmin admin, string id, EmailCampaignInput input, CancellationToken ct)
    {
        var campaign = await db.EmailCampaigns.FirstOrDefaultAsync(item => item.Id == id, ct) ?? throw NotFound();
        var before = ContentSignature(campaign);
        await ApplyAsync(campaign, input, ct);
        if (ContentSignature(campaign) != before) campaign.ContentVersion++;
        campaign.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "email_campaign.updated", id, new { campaign.ContentVersion });
        await db.SaveChangesAsync(ct);
        return ToView(campaign, await CurrentStatusAsync(id, ct));
    }

    public async Task<EmailCampaignView> DuplicateAsync(EmailCampaignAdmin admin, string id, CancellationToken ct)
    {
        var source = await RequireAsync(id, ct);
        var now = clock.GetUtcNow();
        var copy = new EmailCampaign
        {
            Id = EmailCampaignLinks.NewCampaignId(),
            Name = Truncate($"Copy of {source.Name}", 200),
            Subject = source.Subject,
            Preheader = source.Preheader,
            Headline = source.Headline,
            BodyMarkup = source.BodyMarkup,
            ImageStorageKey = source.ImageStorageKey,
            ImageAltText = source.ImageAltText,
            CtaLabel = source.CtaLabel,
            DestinationKind = source.DestinationKind,
            DestinationValue = source.DestinationValue,
            CouponId = source.CouponId,
            CouponCode = source.CouponCode,
            TermsText = source.TermsText,
            AudienceMode = source.AudienceMode,
            SegmentJson = source.SegmentJson,
            ContentVersion = 1,
            IsTemplate = false,
            DuplicatedFromId = source.Id,
            CreatedByAdminId = admin.Id,
            CreatedByAdminName = admin.Name,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.EmailCampaigns.Add(copy);
        Audit(admin, "email_campaign.duplicated", copy.Id, new { from = source.Id });
        await db.SaveChangesAsync(ct);
        return ToView(copy, "draft");
    }

    public async Task DeleteAsync(EmailCampaignAdmin admin, string id, CancellationToken ct)
    {
        var campaign = await db.EmailCampaigns.FirstOrDefaultAsync(item => item.Id == id, ct) ?? throw NotFound();
        if (await db.EmailCampaignRounds.AnyAsync(round => round.CampaignId == id, ct))
        {
            throw ApiException.Conflict("campaign_has_sends", "This campaign has send history, so it is kept for the record. Duplicate it to reuse the content.");
        }

        db.EmailCampaigns.Remove(campaign);
        Audit(admin, "email_campaign.deleted", id, new { campaign.Name });
        await db.SaveChangesAsync(ct);
    }

    // ── Poster ───────────────────────────────────────────────────────────────

    public async Task<EmailCampaignView> SetImageAsync(EmailCampaignAdmin admin, string id, Stream content, CancellationToken ct)
    {
        var campaign = await db.EmailCampaigns.FirstOrDefaultAsync(item => item.Id == id, ct) ?? throw NotFound();
        var maxBytes = Tunables.EmailCampaignImageMaxKb.Value * 1024L;

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0) throw ApiException.Validation("image_empty", "That file is empty.");
        if (buffer.Length > maxBytes)
            throw ApiException.Validation("image_too_large", $"The poster is larger than {Tunables.EmailCampaignImageMaxKb.Value} KB. Use a smaller JPG, PNG or WEBP.");

        var bytes = buffer.ToArray();
        var extension = SniffImage(bytes) ?? throw ApiException.Validation("image_type", "Upload a JPG, PNG or WEBP image.");
        var file = $"{Guid.NewGuid():N}.{extension}";

        buffer.Position = 0;
        await storage.WriteAsync(ImageStorageKey(file), buffer, ct);

        campaign.ImageStorageKey = file;
        campaign.ContentVersion++;
        campaign.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "email_campaign.image_set", id, new { file, bytes = bytes.Length });
        await db.SaveChangesAsync(ct);
        return ToView(campaign, await CurrentStatusAsync(id, ct));
    }

    public async Task<EmailCampaignView> RemoveImageAsync(EmailCampaignAdmin admin, string id, CancellationToken ct)
    {
        var campaign = await db.EmailCampaigns.FirstOrDefaultAsync(item => item.Id == id, ct) ?? throw NotFound();
        if (campaign.ImageStorageKey is not null)
        {
            // The file stays: emails already sent still show it. Only this campaign stops using it.
            campaign.ImageStorageKey = null;
            campaign.ImageAltText = null;
            campaign.ContentVersion++;
            campaign.UpdatedAt = clock.GetUtcNow();
            Audit(admin, "email_campaign.image_removed", id, new { });
            await db.SaveChangesAsync(ct);
        }

        return ToView(campaign, await CurrentStatusAsync(id, ct));
    }

    public static string ImageStorageKey(string file) => $"email-campaigns/images/{file}";

    public static string ImageContentType(string file) => file.EndsWith(".png", StringComparison.Ordinal) ? "image/png"
        : file.EndsWith(".webp", StringComparison.Ordinal) ? "image/webp" : "image/jpeg";

    private static string? SniffImage(byte[] bytes)
    {
        if (bytes.Length > 12 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "jpg";
        if (bytes.Length > 12 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "png";
        if (bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P') return "webp";
        return null;
    }

    // ── Preview and test ─────────────────────────────────────────────────────

    /// <summary>Renders what a recipient would see. Works on unsaved edits: the page sends its current fields.</summary>
    public async Task<EmailCampaignPreview> PreviewAsync(string? id, EmailCampaignInput? input, CancellationToken ct)
    {
        EmailCampaign campaign;
        if (id is null)
        {
            campaign = NewTransient();
        }
        else
        {
            campaign = await db.EmailCampaigns.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, ct) ?? throw NotFound();
        }

        if (input is not null)
        {
            // Apply to a detached copy: a preview never writes.
            campaign = Clone(campaign);
            await ApplyAsync(campaign, input, ct);
        }

        var issues = await ValidateAsync(campaign, clock.GetUtcNow(), probeLinks: false, ct);
        var rendered = await RenderAsync(campaign, EmailCampaignLinks.TestToken(campaign.Id), isTest: false, ct);
        return new EmailCampaignPreview(rendered.Subject, campaign.Preheader, rendered.Html, rendered.Text, rendered.Sections, issues);
    }

    /// <summary>Sends the campaign to ONE address the admin names. Never touches candidates, never needs the sending switch.</summary>
    public async Task<EmailCampaignView> SendTestAsync(EmailCampaignAdmin admin, string id, string to, CancellationToken ct)
    {
        var campaign = await db.EmailCampaigns.FirstOrDefaultAsync(item => item.Id == id, ct) ?? throw NotFound();
        var address = to.Trim();
        try
        {
            AuthEmailAddress.NormalizeOrThrow(address);
        }
        catch (ApiException)
        {
            throw ApiException.Validation("test_address_invalid", "Enter a valid email address for the test.");
        }

        var issues = (await ValidateAsync(campaign, clock.GetUtcNow(), probeLinks: false, ct)).Where(issue => issue.Blocking && issue.Code != "coupon_not_active").ToList();
        if (issues.Count > 0) throw ApiException.Validation("campaign_incomplete", issues[0].Message);

        var since = clock.GetUtcNow().AddDays(-1);
        var testsToday = await db.AuditEvents.AsNoTracking()
            .CountAsync(item => item.Action == "email_campaign.test_sent" && item.ActorId == admin.Id && item.OccurredAt >= since, ct);
        if (testsToday >= Tunables.EmailCampaignTestMaxPerDay.Value)
            throw ApiException.TooManyRequests("test_limit", $"You have sent {testsToday} test emails in the last 24 hours, which is the limit (Admin > Settings > All backend tunables > Email campaigns).");

        var token = EmailCampaignLinks.TestToken(campaign.Id);
        var rendered = await RenderAsync(campaign, token, isTest: true, ct);
        var message = new EmailMessage(
            To: address, Subject: rendered.Subject, TextBody: rendered.Text, HtmlBody: rendered.Html,
            Lane: EmailLane.Marketing, Category: "email-campaign-test", EventKey: "EmailCampaignTest",
            CorrelationId: "ect-" + Guid.NewGuid().ToString("N"),
            Headers: UnsubscribeHeaders(links.UnsubscribeUrl(token)), ReplyTo: NullIfBlank(Tunables.EmailCampaignReplyTo.Value));
        try
        {
            await emailSender.SendAsync(message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Email campaign test send failed for campaign {CampaignId}", id);
            throw ApiException.ServiceUnavailable("email_provider_unavailable", "The test email could not be sent: " + Truncate(ex.Message, 160));
        }

        campaign.LastTestVersion = campaign.ContentVersion;
        campaign.LastTestAt = clock.GetUtcNow();
        campaign.LastTestTo = Truncate(address, 256);
        Audit(admin, "email_campaign.test_sent", id, new { to = AuthEmailAddress.Mask(address), campaign.ContentVersion });
        await db.SaveChangesAsync(ct);
        return ToView(campaign, await CurrentStatusAsync(id, ct));
    }

    internal static IReadOnlyDictionary<string, string> UnsubscribeHeaders(string url) => new Dictionary<string, string>
    {
        ["List-Unsubscribe"] = $"<{url}>",
        ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
    };

    /// <summary>Renders one campaign for one set of links (a test token, a preview token, or a real recipient's token).</summary>
    internal async Task<EmailCampaignRendered> RenderAsync(EmailCampaign campaign, string token, bool isTest, CancellationToken ct)
    {
        var content = await BuildContentAsync(campaign, ct);
        return RenderContent(content, token, isTest);
    }

    internal EmailCampaignRendered RenderContent(EmailCampaignContent content, string token, bool isTest)
    {
        var hasButton = !string.IsNullOrWhiteSpace(content.CtaLabel) && !string.IsNullOrWhiteSpace(content.DestinationUrl);
        var context = new EmailCampaignRenderContext(
            Tunables.EmailCampaignBrandName.Value.Trim(),
            Tunables.EmailCampaignSupportEmail.Value.Trim(),
            NullIfBlank(Tunables.EmailCampaignFooterCredit.Value),
            content.ImageFile is null ? null : links.ImageUrl(content.ImageFile),
            hasButton ? links.ClickUrl(token) : null,
            links.UnsubscribeUrl(token),
            isTest);
        return EmailCampaignRenderer.Render(content, context);
    }

    /// <summary>Freezes what the recipient sees from the campaign row. The coupon summary is worked out from the live code.</summary>
    internal async Task<EmailCampaignContent> BuildContentAsync(EmailCampaign campaign, CancellationToken ct)
    {
        var destination = links.ResolveDestination(campaign.DestinationKind, campaign.DestinationValue).Url;
        string? couponCode = null;
        string? summary = null;
        if (!string.IsNullOrWhiteSpace(campaign.CouponId))
        {
            var coupon = await db.BillingCoupons.AsNoTracking().FirstOrDefaultAsync(item => item.Id == campaign.CouponId, ct);
            if (coupon is not null)
            {
                var terms = CouponTerms.From(coupon);
                couponCode = coupon.Code.ToUpperInvariant();
                summary = CouponSummary(terms, coupon);
            }
        }

        return new EmailCampaignContent(
            campaign.Id, campaign.Name, campaign.Subject, campaign.Preheader, campaign.Headline, campaign.BodyMarkup,
            campaign.ImageStorageKey, campaign.ImageAltText, campaign.CtaLabel, destination,
            campaign.CouponId, couponCode, summary, campaign.TermsText);
    }

    private static string CouponSummary(CouponTerms terms, BillingCoupon coupon)
    {
        var text = CouponRules.DescribeOffer(terms);
        text = terms.AppliesToAll ? text : text + " on selected packages";
        if (terms.MinimumSubtotal is > 0) text += $", minimum order {terms.Currency} {terms.MinimumSubtotal:0.00}";
        if (coupon.EndsAt is { } ends) text += $". Valid until {LondonTime.Format(ends)}";
        return text + ".";
    }

    // ── Validation ───────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<EmailCampaignIssue>> ValidateAsync(EmailCampaign campaign, DateTimeOffset at, bool probeLinks, CancellationToken ct)
    {
        var issues = new List<EmailCampaignIssue>();
        if (string.IsNullOrWhiteSpace(campaign.Subject))
            issues.Add(new("subject", "subject_missing", "Write the email subject.", true));
        else if (campaign.Subject.Length > 78)
            issues.Add(new("subject", "subject_long", "Long subjects are cut off in many inboxes. Under 78 characters is safest.", false));

        if (string.IsNullOrWhiteSpace(campaign.BodyMarkup) && campaign.ImageStorageKey is null)
            issues.Add(new("body", "body_missing", "Write the message or add a poster.", true));

        if (campaign.ImageStorageKey is not null)
        {
            if (string.IsNullOrWhiteSpace(campaign.ImageAltText))
                issues.Add(new("imageAltText", "alt_missing", "Add a short description of the poster for people whose email hides images.", false));
            if (campaign.ImageStorageKey.EndsWith(".webp", StringComparison.Ordinal))
                issues.Add(new("image", "webp_support", "WEBP posters do not show in some Outlook versions. A JPG or PNG works everywhere.", false));
        }

        var hasKind = campaign.DestinationKind != EmailCampaignDestinationKinds.None;
        var hasLabel = !string.IsNullOrWhiteSpace(campaign.CtaLabel);
        if (hasKind && !hasLabel) issues.Add(new("ctaLabel", "cta_label_missing", "Write the button text.", true));
        if (!hasKind && hasLabel) issues.Add(new("destinationKind", "cta_destination_missing", "Choose where the button goes, or clear the button text.", true));

        string? destinationUrl = null;
        if (hasKind)
        {
            var resolved = links.ResolveDestination(campaign.DestinationKind, campaign.DestinationValue);
            if (resolved.Error is not null) issues.Add(new("destinationValue", "destination_invalid", resolved.Error, true));
            destinationUrl = resolved.Url;
        }

        if (probeLinks && campaign.DestinationKind == EmailCampaignDestinationKinds.CustomUrl && destinationUrl is not null)
        {
            var probe = await links.ProbeAsync(destinationUrl, ct);
            if (!probe.Ok && probe.Message is not null) issues.Add(new("destinationValue", "destination_unreachable", probe.Message, probe.Blocking));
        }

        if (!string.IsNullOrWhiteSpace(campaign.CouponId))
        {
            if (campaign.DestinationKind is not (EmailCampaignDestinationKinds.Packages or EmailCampaignDestinationKinds.AppPage))
            {
                issues.Add(new("couponId", "coupon_needs_app_destination",
                    "A code can only be carried to checkout when the button opens Subscription & Packages or a page in the app.", true));
            }

            var couponIssue = await CouponIssueAsync(campaign.CouponId, at, ct);
            if (couponIssue is not null) issues.Add(couponIssue);
        }
        else if (!string.IsNullOrWhiteSpace(campaign.TermsText))
        {
            issues.Add(new("termsText", "terms_without_coupon", "The terms line is shown even though no code is selected. Clear it if it is about a code.", false));
        }

        if (!links.PublicAddressesConfigured)
            issues.Add(new("settings", "public_addresses_missing", "The public Web App and API addresses are not set, so the links in the email cannot be built.", true));

        return issues;
    }

    /// <summary>Why the chosen code cannot be used at <paramref name="at"/>, in words an owner can act on; null when it is live.</summary>
    internal async Task<EmailCampaignIssue?> CouponIssueAsync(string couponId, DateTimeOffset at, CancellationToken ct)
    {
        var coupon = await db.BillingCoupons.AsNoTracking().FirstOrDefaultAsync(item => item.Id == couponId, ct);
        if (coupon is null)
            return new EmailCampaignIssue("couponId", "coupon_not_found", "The selected discount code no longer exists. Choose another or remove it.", true);

        var status = CouponRules.EffectiveStatus(CouponTerms.From(coupon), coupon.RedemptionCount, at);
        if (status == CouponStatusNames.Active) return null;
        var reason = status switch
        {
            CouponStatusNames.Scheduled => "has not started yet at the time this campaign would send",
            CouponStatusNames.Expired => "has expired",
            CouponStatusNames.Exhausted => "has reached its usage limit",
            CouponStatusNames.Paused => "is paused",
            CouponStatusNames.Draft => "is still a draft",
            _ => "is not active",
        };
        return new EmailCampaignIssue("couponId", "coupon_not_active", $"Discount code {coupon.Code.ToUpperInvariant()} {reason}. Fix the code on Admin > Marketing > Discount Codes, or choose another.", true);
    }

    // ── Planning and approving a send round ──────────────────────────────────

    public async Task<EmailCampaignPlan> PlanAsync(string id, EmailCampaignPlanRequest request, CancellationToken ct)
    {
        var campaign = await RequireAsync(id, ct);
        var (plan, _) = await BuildPlanAsync(campaign, request, withSample: true, probeLinks: true, ct);
        return plan;
    }

    private async Task<(EmailCampaignPlan Plan, IReadOnlyList<EmailCampaignPerson> People)> BuildPlanAsync(
        EmailCampaign campaign, EmailCampaignPlanRequest request, bool withSample, bool probeLinks, CancellationToken ct)
    {
        // The database stores instants in UTC only; a time sent with another offset is converted here, not rejected later.
        request = request with { ScheduledAt = request.ScheduledAt?.ToUniversalTime() };
        var now = clock.GetUtcNow();
        var mode = request.Mode == EmailCampaignRoundModes.Resend ? EmailCampaignRoundModes.Resend : EmailCampaignRoundModes.Next;
        var effectiveAt = request.ScheduledAt is { } scheduled && scheduled > now ? scheduled : now;
        var issues = (await ValidateAsync(campaign, effectiveAt, probeLinks, ct)).ToList();

        IReadOnlyList<EmailCampaignPerson> people;
        string? scope = null;
        if (mode == EmailCampaignRoundModes.Resend)
        {
            scope = request.ResendScope;
            if (scope is not (EmailCampaignResendScopes.Round or EmailCampaignResendScopes.All or EmailCampaignResendScopes.Failed))
            {
                issues.Add(new("resendScope", "resend_scope", "Choose who to send again to: one earlier round, everyone previously sent, or the failed ones.", true));
                people = [];
            }
            else if (scope == EmailCampaignResendScopes.Round
                     && !await db.EmailCampaignRounds.AnyAsync(round => round.Id == request.ResendOfRoundId && round.CampaignId == campaign.Id, ct))
            {
                issues.Add(new("resendOfRoundId", "resend_round", "Choose which earlier round to send again.", true));
                people = [];
            }
            else
            {
                people = await audience.SelectResendAsync(campaign, scope, request.ResendOfRoundId, ct);
            }
        }
        else
        {
            int? size = request.All == true ? null : request.Size;
            if (request.All != true && size is null or <= 0)
            {
                issues.Add(new("size", "size_missing", "Choose how many people to send to, or All remaining.", true));
                people = [];
            }
            else
            {
                people = await audience.SelectNextAsync(campaign, size, ct);
            }
        }

        var counts = await audience.CountsAsync(campaign, ct);
        var capacity = await audience.CapacityAsync(ct);
        var sendingEnabled = Tunables.EmailCampaignSendingEnabled.Value;
        var testCurrent = campaign.LastTestVersion == campaign.ContentVersion && campaign.LastTestAt is not null;
        var email = (await runtimeSettings.GetAsync(ct)).Email;
        var (fromAddress, fromName) = EmailLanes.ResolveSender(email.ToSnapshot(), EmailLane.Marketing);
        var providerReady = (email.SmtpEnabled && !string.IsNullOrWhiteSpace(email.SmtpHost)) || (email.BrevoEnabled && !string.IsNullOrWhiteSpace(email.BrevoApiKey));

        if (!providerReady) issues.Add(new("settings", "provider_not_configured", "The email provider is not configured on this server.", true));
        if (!sendingEnabled)
            issues.Add(new("settings", "sending_off", "Real sends are switched off. Switch on 'Allow real campaign sends' in Admin > Settings > All backend tunables > Email campaigns when you are ready.", true));
        if (!testCurrent)
            issues.Add(new("test", "test_not_current", "Send a test email of this exact version to yourself, open it in Gmail and Outlook, and check it before a real send.", true));
        if (request.ScheduledAt is { } scheduledFor && scheduledFor <= now.AddMinutes(1))
            issues.Add(new("scheduledAt", "schedule_past", "Pick a time at least a few minutes from now, or send immediately.", true));
        if (people.Count == 0 && issues.All(issue => issue.Field != "size" && issue.Field != "resendScope" && issue.Field != "resendOfRoundId"))
        {
            issues.Add(new("cohort", "nobody_left", mode == EmailCampaignRoundModes.Next
                ? "Nobody is left to send to: everyone eligible has already been targeted by this campaign."
                : "Nobody in that group can be emailed again (they may have unsubscribed or been suppressed).", true));
        }

        if (!capacity.Ready && capacity.Problem is not null) issues.Add(new("capacity", "capacity_unknown", capacity.Problem, true));
        else if (people.Count > capacity.Available)
        {
            issues.Add(new("capacity", "capacity_exceeded",
                $"This send needs {people.Count:N0} emails but the plan has only {capacity.Available:N0} usable left (after keeping {capacity.Reserve:N0} back for sign-in codes). Send a smaller batch, or ask the owner to approve a paid upgrade first.", true));
        }

        var active = await db.EmailCampaignRounds.AsNoTracking()
            .Where(round => round.CampaignId == campaign.Id && (round.State == EmailCampaignRoundStates.Scheduled || round.State == EmailCampaignRoundStates.Sending || round.State == EmailCampaignRoundStates.Paused))
            .OrderBy(round => round.Number).FirstOrDefaultAsync(ct);
        if (active is not null)
            issues.Add(new("rounds", "round_in_progress", $"Round {active.Number} is still {active.State}. Let it finish, or cancel it, before starting another.", true));

        var previouslySent = await db.EmailCampaignRecipients.AsNoTracking().CountAsync(r => r.CampaignId == campaign.Id && r.SentAt != null, ct);
        var capacityOk = capacity.Ready && people.Count <= capacity.Available;
        var cost = capacityOk
            ? $"No new provider fee: this send uses {people.Count:N0} of the {capacity.Available:N0} emails left on {capacity.Provider}. The send stops by itself if the allowance runs out."
            : $"Blocked to protect you from extra cost: {capacity.Provider} has {capacity.Available:N0} usable emails left. Nothing is sent that would need a paid add-on or upgrade.";
        var sample = withSample ? people.Take(5).Select(person => AuthEmailAddress.Mask(person.Email)).ToList() : new List<string>();

        var plan = new EmailCampaignPlan(
            mode, scope, people.Count, counts, previouslySent, campaign.ContentVersion, capacity, capacityOk, sendingEnabled, testCurrent,
            fromName ?? string.Empty, fromAddress ?? string.Empty, Tunables.EmailCampaignReplyTo.Value.Trim(), sample, issues,
            issues.All(issue => !issue.Blocking), cost, request.ScheduledAt);
        return (plan, people);
    }

    /// <summary>
    /// Approves a round: re-checks everything the review showed, freezes the content, picks the exact people and queues one ledger line
    /// each. One transaction holding a row lock on the campaign, so a double click, a reload or two admins at once can only ever create
    /// one round, and rounds can never overlap.
    /// </summary>
    public async Task<EmailCampaignRoundView> CreateRoundAsync(EmailCampaignAdmin admin, string id, EmailCampaignRoundRequest request, CancellationToken ct)
    {
        request = request with { ScheduledAt = request.ScheduledAt?.ToUniversalTime() };
        if (string.IsNullOrWhiteSpace(request.RequestKey) || request.RequestKey.Length > 64)
            throw ApiException.Validation("request_key", "The request is missing its key. Reload the page and try again.");
        var campaign = await RequireAsync(id, ct);
        var now = clock.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Row lock: concurrent approvals of the same campaign queue up here.
        await db.EmailCampaigns.Where(item => item.Id == id).ExecuteUpdateAsync(set => set.SetProperty(item => item.UpdatedAt, now), ct);

        var existing = await db.EmailCampaignRounds.AsNoTracking().FirstOrDefaultAsync(round => round.CampaignId == id && round.RequestKey == request.RequestKey, ct);
        if (existing is not null)
        {
            await transaction.CommitAsync(ct);
            return ToRoundView(existing, (await TotalsAsync(db.EmailCampaignRecipients.AsNoTracking().Where(r => r.RoundId == existing.Id), r => r.RoundId, ct)).GetValueOrDefault(existing.Id) ?? EmptyTotals);
        }

        // Re-read under the lock: the content version and the counts are what the owner approved, not what they were a minute ago.
        campaign = await db.EmailCampaigns.AsNoTracking().FirstAsync(item => item.Id == id, ct);
        var planRequest = new EmailCampaignPlanRequest(request.Mode, request.Size, request.All, request.ResendScope, request.ResendOfRoundId, request.ScheduledAt);
        // The live link check already ran in the review (plan) step; it is not repeated while the campaign row is locked.
        var (plan, people) = await BuildPlanAsync(campaign, planRequest, withSample: false, probeLinks: false, ct);

        if (request.ContentVersion != campaign.ContentVersion)
            throw ApiException.Conflict("content_changed", "The campaign was edited after you opened the review. Review the new version before sending.");
        var blocking = plan.Issues.FirstOrDefault(issue => issue.Blocking);
        if (blocking is not null) throw ApiException.Conflict("send_blocked", blocking.Message);
        if (!request.ConfirmTestSeen || !request.ConfirmNoExtraCost)
            throw ApiException.Validation("confirmation_missing", "Confirm that you saw the received test email and that no extra cost applies.");
        if (plan.Mode == EmailCampaignRoundModes.Resend && !request.ConfirmRepeat)
            throw ApiException.Validation("confirmation_missing", "A repeat send needs its own confirmation: these people already received this campaign.");
        if (request.ExpectedCount != plan.Cohort)
            throw ApiException.Conflict("audience_changed", $"The audience changed while you were reviewing: it is now {plan.Cohort:N0} people, not {request.ExpectedCount:N0}. Review the new count.");

        var number = (await db.EmailCampaignRounds.Where(round => round.CampaignId == id).MaxAsync(round => (int?)round.Number, ct) ?? 0) + 1;
        var content = await BuildContentAsync(campaign, ct);
        var scheduled = request.ScheduledAt is { } at && at > now ? at : (DateTimeOffset?)null;
        var round = new EmailCampaignRound
        {
            Id = EmailCampaignLinks.NewRoundId(),
            CampaignId = id,
            Number = number,
            Mode = plan.Mode,
            ResendScope = plan.ResendScope,
            ResendOfRoundId = plan.Mode == EmailCampaignRoundModes.Resend && plan.ResendScope == EmailCampaignResendScopes.Round ? request.ResendOfRoundId : null,
            RequestedBatchSize = plan.Mode == EmailCampaignRoundModes.Next && request.All != true ? request.Size : null,
            IntendedCount = people.Count,
            EligibleAtSelection = plan.Counts.Eligible,
            PreviouslyTargeted = plan.Counts.PreviouslyTargeted,
            State = scheduled is null ? EmailCampaignRoundStates.Sending : EmailCampaignRoundStates.Scheduled,
            ContentVersion = campaign.ContentVersion,
            ContentSnapshotJson = System.Text.Json.JsonSerializer.Serialize(content),
            AudienceMode = campaign.AudienceMode,
            SegmentJson = campaign.SegmentJson,
            RequestKey = request.RequestKey,
            ApprovedByAdminId = admin.Id,
            ApprovedByAdminName = admin.Name,
            ApprovedAt = now,
            ScheduledAt = scheduled,
            StartedAt = scheduled is null ? now : null,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.EmailCampaignRounds.Add(round);
        await db.SaveChangesAsync(ct);

        foreach (var chunk in people.Chunk(500))
        {
            db.EmailCampaignRecipients.AddRange(chunk.Select(person => new EmailCampaignRecipient
            {
                Id = EmailCampaignLinks.NewRecipientId(),
                CampaignId = id,
                RoundId = round.Id,
                AccountId = person.AccountId,
                Email = person.Email,
                NormalizedEmail = person.NormalizedEmail,
                Status = EmailCampaignRecipientStatuses.Queued,
                IdempotencyKey = EmailCampaignLinks.IdempotencyKey(round.Id, person.NormalizedEmail),
                ClickToken = EmailCampaignLinks.NewClickToken(),
                CreatedAt = now,
                UpdatedAt = now,
            }));
            await db.SaveChangesAsync(ct);
            foreach (var entry in db.ChangeTracker.Entries<EmailCampaignRecipient>().ToList()) entry.State = EntityState.Detached;
        }

        Audit(admin, "email_campaign.round_approved", id, new
        {
            round = number, mode = plan.Mode, scope = plan.ResendScope, people = people.Count, eligible = plan.Counts.Eligible,
            previouslyTargeted = plan.Counts.PreviouslyTargeted, contentVersion = campaign.ContentVersion, scheduledAt = scheduled,
            capacityAvailable = plan.Capacity.Available,
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation("Email campaign {CampaignId} round {Round} approved by {Admin} for {Count} people", id, number, admin.Id, people.Count);
        return ToRoundView(round, new EmailCampaignTotals(people.Count, people.Count, 0, 0, 0, 0, 0, 0, 0));
    }

    public async Task<EmailCampaignRoundView> PauseRoundAsync(EmailCampaignAdmin admin, string id, string roundId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var changed = await db.EmailCampaignRounds
            .Where(round => round.Id == roundId && round.CampaignId == id && round.State == EmailCampaignRoundStates.Sending)
            .ExecuteUpdateAsync(set => set.SetProperty(round => round.State, EmailCampaignRoundStates.Paused)
                .SetProperty(round => round.PausedAt, now).SetProperty(round => round.UpdatedAt, now), ct);
        if (changed == 0) throw ApiException.Conflict("round_not_sending", "Only a round that is sending can be paused.");
        Audit(admin, "email_campaign.round_paused", id, new { roundId });
        await db.SaveChangesAsync(ct);
        return await RoundViewAsync(roundId, ct);
    }

    public async Task<EmailCampaignRoundView> ResumeRoundAsync(EmailCampaignAdmin admin, string id, string roundId, CancellationToken ct)
    {
        var round = await db.EmailCampaignRounds.AsNoTracking().FirstOrDefaultAsync(item => item.Id == roundId && item.CampaignId == id, ct) ?? throw NotFound();
        if (round.State != EmailCampaignRoundStates.Paused) throw ApiException.Conflict("round_not_paused", "Only a paused round can be resumed.");

        // The code and the link are checked again: a pause can be long enough for a code to expire.
        var content = System.Text.Json.JsonSerializer.Deserialize<EmailCampaignContent>(round.ContentSnapshotJson);
        var now = clock.GetUtcNow();
        if (content?.CouponId is { Length: > 0 } couponId && await CouponIssueAsync(couponId, now, ct) is { } couponIssue)
            throw ApiException.Conflict("coupon_not_active", couponIssue.Message);

        var changed = await db.EmailCampaignRounds
            .Where(item => item.Id == roundId && item.CampaignId == id && item.State == EmailCampaignRoundStates.Paused)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.State, EmailCampaignRoundStates.Sending)
                .SetProperty(item => item.StartedAt, item => item.StartedAt ?? now).SetProperty(item => item.UpdatedAt, now), ct);
        if (changed == 0) throw ApiException.Conflict("round_not_paused", "Only a paused round can be resumed.");
        Audit(admin, "email_campaign.round_resumed", id, new { roundId });
        await db.SaveChangesAsync(ct);
        return await RoundViewAsync(roundId, ct);
    }

    public async Task<EmailCampaignRoundView> CancelRoundAsync(EmailCampaignAdmin admin, string id, string roundId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var changed = await db.EmailCampaignRounds
            .Where(round => round.Id == roundId && round.CampaignId == id
                && (round.State == EmailCampaignRoundStates.Scheduled || round.State == EmailCampaignRoundStates.Sending || round.State == EmailCampaignRoundStates.Paused))
            .ExecuteUpdateAsync(set => set.SetProperty(round => round.State, EmailCampaignRoundStates.Cancelled)
                .SetProperty(round => round.CompletedAt, now).SetProperty(round => round.UpdatedAt, now), ct);
        if (changed == 0) throw ApiException.Conflict("round_not_active", "That round has already finished or been cancelled.");

        // People never attempted can be chosen again by a later round; messages already being sent finish as they are.
        var dropped = await db.EmailCampaignRecipients
            .Where(recipient => recipient.RoundId == roundId && recipient.Status == EmailCampaignRecipientStatuses.Queued)
            .ExecuteUpdateAsync(set => set.SetProperty(recipient => recipient.Status, EmailCampaignRecipientStatuses.Cancelled)
                .SetProperty(recipient => recipient.ErrorCode, "round_cancelled").SetProperty(recipient => recipient.UpdatedAt, now), ct);
        Audit(admin, "email_campaign.round_cancelled", id, new { roundId, notSent = dropped });
        await db.SaveChangesAsync(ct);
        return await RoundViewAsync(roundId, ct);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private async Task<EmailCampaignRoundView> RoundViewAsync(string roundId, CancellationToken ct)
    {
        var round = await db.EmailCampaignRounds.AsNoTracking().FirstAsync(item => item.Id == roundId, ct);
        var totals = await TotalsAsync(db.EmailCampaignRecipients.AsNoTracking().Where(r => r.RoundId == roundId), r => r.RoundId, ct);
        return ToRoundView(round, totals.GetValueOrDefault(roundId) ?? EmptyTotals);
    }

    private async Task<EmailCampaign> RequireAsync(string id, CancellationToken ct)
        => await db.EmailCampaigns.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, ct) ?? throw NotFound();

    private static ApiException NotFound() => ApiException.NotFound("campaign_not_found", "That campaign does not exist.");

    private async Task<string> CurrentStatusAsync(string id, CancellationToken ct)
        => StatusOf(await db.EmailCampaignRounds.AsNoTracking().Where(round => round.CampaignId == id).ToListAsync(ct));

    /// <summary>draft until a round is approved; then the state of the round in flight; completed once every round is over.</summary>
    internal static string StatusOf(IReadOnlyCollection<EmailCampaignRound> rounds)
    {
        if (rounds.Count == 0) return "draft";
        if (rounds.Any(round => round.State == EmailCampaignRoundStates.Sending)) return "sending";
        if (rounds.Any(round => round.State == EmailCampaignRoundStates.Paused)) return "paused";
        if (rounds.Any(round => round.State == EmailCampaignRoundStates.Scheduled)) return "scheduled";
        return rounds.All(round => round.State == EmailCampaignRoundStates.Cancelled) ? "cancelled" : "completed";
    }

    internal static readonly EmailCampaignTotals EmptyTotals = new(0, 0, 0, 0, 0, 0, 0, 0, 0);

    private static async Task<Dictionary<string, EmailCampaignTotals>> TotalsAsync(
        IQueryable<EmailCampaignRecipient> source, Expression<Func<EmailCampaignRecipient, string>> key, CancellationToken ct)
    {
        var rows = await source.GroupBy(key).Select(group => new
        {
            group.Key,
            Targeted = group.Count(r => r.Status != EmailCampaignRecipientStatuses.Cancelled),
            Queued = group.Count(r => r.Status == EmailCampaignRecipientStatuses.Queued || r.Status == EmailCampaignRecipientStatuses.Sending),
            Sent = group.Count(r => r.SentAt != null),
            Delivered = group.Count(r => r.Status == EmailCampaignRecipientStatuses.Delivered),
            Failed = group.Count(r => r.Status == EmailCampaignRecipientStatuses.Failed),
            Bounced = group.Count(r => r.Status == EmailCampaignRecipientStatuses.Bounced),
            Skipped = group.Count(r => r.Status == EmailCampaignRecipientStatuses.Skipped),
            Clicked = group.Count(r => r.ClickedAt != null),
            Unsubscribed = group.Count(r => r.UnsubscribedAt != null),
        }).ToListAsync(ct);
        return rows.ToDictionary(
            row => row.Key,
            row => new EmailCampaignTotals(row.Targeted, row.Queued, row.Sent, row.Delivered, row.Failed, row.Bounced, row.Skipped, row.Clicked, row.Unsubscribed));
    }

    private EmailCampaignView ToView(EmailCampaign c, string status) => new(
        c.Id, c.Name, c.Subject, c.Preheader, c.Headline, c.BodyMarkup,
        c.ImageStorageKey is null ? null : links.ImageUrl(c.ImageStorageKey), c.ImageAltText, c.CtaLabel,
        c.DestinationKind, c.DestinationValue, links.ResolveDestination(c.DestinationKind, c.DestinationValue).Url,
        c.CouponId, c.CouponCode, c.TermsText, c.AudienceMode, c.SegmentJson, c.ContentVersion, c.IsTemplate, c.DuplicatedFromId,
        c.LastTestVersion, c.LastTestAt, c.LastTestTo, c.LastTestAt is not null && c.LastTestVersion == c.ContentVersion,
        status, c.CreatedByAdminName, c.CreatedAt, c.UpdatedAt);

    private static EmailCampaignRoundView ToRoundView(EmailCampaignRound r, EmailCampaignTotals totals) => new(
        r.Id, r.Number, r.Mode, r.ResendScope, r.ResendOfRoundId, r.RequestedBatchSize, r.IntendedCount, r.State, r.ContentVersion,
        r.ApprovedByAdminName, r.ApprovedAt, r.ScheduledAt, r.StartedAt, r.PausedAt, r.CompletedAt, totals);

    private static string ContentSignature(EmailCampaign c) => string.Join('\u001f',
        c.Subject, c.Preheader, c.Headline, c.BodyMarkup, c.ImageStorageKey, c.ImageAltText, c.CtaLabel, c.DestinationKind,
        c.DestinationValue, c.CouponId, c.TermsText);

    private EmailCampaign NewTransient()
    {
        var now = clock.GetUtcNow();
        return new EmailCampaign
        {
            Id = "preview",
            Name = "Preview",
            Subject = string.Empty,
            AudienceMode = Tunables.EmailCampaignDefaultAudience.Value.Trim().ToLowerInvariant(),
            CreatedByAdminId = "preview",
            CreatedByAdminName = "Preview",
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private static EmailCampaign Clone(EmailCampaign c) => new()
    {
        Id = c.Id, Name = c.Name, Subject = c.Subject, Preheader = c.Preheader, Headline = c.Headline, BodyMarkup = c.BodyMarkup,
        ImageStorageKey = c.ImageStorageKey, ImageAltText = c.ImageAltText, CtaLabel = c.CtaLabel, DestinationKind = c.DestinationKind,
        DestinationValue = c.DestinationValue, CouponId = c.CouponId, CouponCode = c.CouponCode, TermsText = c.TermsText,
        AudienceMode = c.AudienceMode, SegmentJson = c.SegmentJson, ContentVersion = c.ContentVersion, IsTemplate = c.IsTemplate,
        DuplicatedFromId = c.DuplicatedFromId, LastTestVersion = c.LastTestVersion, LastTestAt = c.LastTestAt, LastTestTo = c.LastTestTo,
        CreatedByAdminId = c.CreatedByAdminId, CreatedByAdminName = c.CreatedByAdminName, CreatedAt = c.CreatedAt, UpdatedAt = c.UpdatedAt,
    };

    private async Task ApplyAsync(EmailCampaign c, EmailCampaignInput input, CancellationToken ct)
    {
        if (input.Name is not null) c.Name = Clean(input.Name, 200, "name") ?? "Untitled campaign";
        if (input.Subject is not null) c.Subject = Clean(input.Subject, 300, "subject") ?? string.Empty;
        if (input.Preheader is not null) c.Preheader = Clean(input.Preheader, 300, "preheader");
        if (input.Headline is not null) c.Headline = Clean(input.Headline, 200, "headline");
        if (input.Body is not null)
        {
            if (input.Body.Length > MaxBodyLength) throw FieldTooLong("body", MaxBodyLength);
            c.BodyMarkup = input.Body.Replace("\r\n", "\n").Trim();
        }

        if (input.ImageAltText is not null) c.ImageAltText = Clean(input.ImageAltText, 300, "imageAltText");
        if (input.CtaLabel is not null) c.CtaLabel = Clean(input.CtaLabel, 80, "ctaLabel");
        if (input.TermsText is not null) c.TermsText = Clean(input.TermsText, 500, "termsText");

        if (input.DestinationKind is not null)
        {
            if (!EmailCampaignDestinationKinds.All.Contains(input.DestinationKind))
                throw ApiException.Validation("destination_kind", "Choose none, Subscription & Packages, an approved page or a web address.",
                    [new ApiFieldError("destinationKind", "invalid", "Unknown destination.")]);
            c.DestinationKind = input.DestinationKind;
        }

        if (input.DestinationValue is not null) c.DestinationValue = Clean(input.DestinationValue, 1000, "destinationValue");
        if (c.DestinationKind is EmailCampaignDestinationKinds.None or EmailCampaignDestinationKinds.Packages) c.DestinationValue = null;

        if (input.CouponId is not null)
        {
            var couponId = input.CouponId.Trim();
            if (couponId.Length == 0)
            {
                c.CouponId = null;
                c.CouponCode = null;
            }
            else if (!string.Equals(couponId, c.CouponId, StringComparison.Ordinal))
            {
                var coupon = await db.BillingCoupons.AsNoTracking().FirstOrDefaultAsync(item => item.Id == couponId, ct)
                             ?? throw ApiException.Validation("coupon_not_found", "That discount code does not exist.", [new ApiFieldError("couponId", "invalid", "Unknown code.")]);
                var status = CouponRules.EffectiveStatus(CouponTerms.From(coupon), coupon.RedemptionCount, clock.GetUtcNow());
                if (status is not (CouponStatusNames.Active or CouponStatusNames.Scheduled))
                    throw ApiException.Validation("coupon_not_active", $"Discount code {coupon.Code.ToUpperInvariant()} is {status}. Only a live or scheduled code can be used.",
                        [new ApiFieldError("couponId", "invalid", "Code is not live.")]);
                c.CouponId = coupon.Id;
                c.CouponCode = coupon.Code;
            }
        }

        if (input.AudienceMode is not null)
        {
            if (!EmailCampaignAudienceModes.All.Contains(input.AudienceMode))
                throw ApiException.Validation("audience_mode", "Choose all registered accounts or opted-in accounts only.", [new ApiFieldError("audienceMode", "invalid", "Unknown audience.")]);
            c.AudienceMode = input.AudienceMode;
        }

        if (input.SegmentJson is not null)
        {
            var segment = string.IsNullOrWhiteSpace(input.SegmentJson) ? "{}" : input.SegmentJson.Trim();
            if (segment.Length > 2000) throw FieldTooLong("segmentJson", 2000);
            await audience.EligibleAsync(segment, c.AudienceMode, true, ct); // parses and checks the professions and plans exist
            c.SegmentJson = segment;
        }

        if (input.IsTemplate is { } template) c.IsTemplate = template;
    }

    private static string? Clean(string? value, int max, string field)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw FieldTooLong(field, max);
        return text;
    }

    private static ApiException FieldTooLong(string field, int max)
        => ApiException.Validation("field_too_long", $"That text is too long (at most {max:N0} characters).", [new ApiFieldError(field, "too_long", $"At most {max:N0} characters.")]);

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private void Audit(EmailCampaignAdmin admin, string action, string resourceId, object details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            ActorId = admin.Id,
            ActorName = Truncate(admin.Name, 128),
            Action = action,
            ResourceType = AuditType,
            ResourceId = Truncate(resourceId, 64),
            Details = System.Text.Json.JsonSerializer.Serialize(details),
            OccurredAt = clock.GetUtcNow(),
        });
}

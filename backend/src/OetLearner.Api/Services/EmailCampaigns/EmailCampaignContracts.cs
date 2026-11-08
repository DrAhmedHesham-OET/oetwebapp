namespace OetLearner.Api.Services.EmailCampaigns;

/// <summary>The signed-in admin performing an action (audit trail and approval record).</summary>
public sealed record EmailCampaignAdmin(string Id, string Name, string? Email);

/// <summary>Create or edit a campaign. A null field leaves the stored value unchanged; an empty text clears an optional one.</summary>
public sealed record EmailCampaignInput(
    string? Name,
    string? Subject,
    string? Preheader,
    string? Headline,
    string? Body,
    string? ImageAltText,
    string? CtaLabel,
    string? DestinationKind,
    string? DestinationValue,
    string? CouponId,
    string? TermsText,
    string? AudienceMode,
    string? SegmentJson,
    bool? IsTemplate);

/// <summary>One thing wrong (or worth knowing) about a campaign. A blocking issue stops a real send; it never stops saving a draft.</summary>
public sealed record EmailCampaignIssue(string Field, string Code, string Message, bool Blocking);

public sealed record EmailCampaignTotals(
    int Targeted,
    int Queued,
    int Sent,
    int Delivered,
    int Failed,
    int Bounced,
    int Skipped,
    int Clicked,
    int Unsubscribed);

public sealed record EmailCampaignView(
    string Id,
    string Name,
    string Subject,
    string? Preheader,
    string? Headline,
    string Body,
    string? ImageUrl,
    string? ImageAltText,
    string? CtaLabel,
    string DestinationKind,
    string? DestinationValue,
    string? DestinationUrl,
    string? CouponId,
    string? CouponCode,
    string? TermsText,
    string AudienceMode,
    string SegmentJson,
    int ContentVersion,
    bool IsTemplate,
    string? DuplicatedFromId,
    int LastTestVersion,
    DateTimeOffset? LastTestAt,
    string? LastTestTo,
    bool TestCurrent,
    string Status,
    string CreatedByAdminName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record EmailCampaignRoundView(
    string Id,
    int Number,
    string Mode,
    string? ResendScope,
    string? ResendOfRoundId,
    int? RequestedBatchSize,
    int IntendedCount,
    string State,
    int ContentVersion,
    string ApprovedByAdminName,
    DateTimeOffset ApprovedAt,
    DateTimeOffset? ScheduledAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? PausedAt,
    DateTimeOffset? CompletedAt,
    EmailCampaignTotals Totals);

public sealed record EmailCampaignListItem(
    string Id,
    string Name,
    string Subject,
    bool IsTemplate,
    string Status,
    int ContentVersion,
    int Rounds,
    EmailCampaignTotals Totals,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastSendAt,
    string CreatedByAdminName);

public sealed record EmailCampaignDetail(
    EmailCampaignView Campaign,
    IReadOnlyList<EmailCampaignRoundView> Rounds,
    EmailCampaignTotals Totals,
    IReadOnlyList<EmailCampaignIssue> Issues);

public sealed record EmailCampaignPreview(
    string Subject,
    string? Preheader,
    string Html,
    string Text,
    IReadOnlyList<string> Sections,
    IReadOnlyList<EmailCampaignIssue> Issues);

/// <summary>Which people a round would reach. <c>Size</c> or <c>All</c> for a next round; <c>ResendScope</c> for a resend.</summary>
public sealed record EmailCampaignPlanRequest(
    string? Mode,
    int? Size,
    bool? All,
    string? ResendScope,
    string? ResendOfRoundId,
    DateTimeOffset? ScheduledAt);

/// <summary>Everything the owner confirms before a real send: the exact people, the content version, the allowance and the cost.</summary>
public sealed record EmailCampaignPlan(
    string Mode,
    string? ResendScope,
    int Cohort,
    EmailCampaignAudienceCounts Counts,
    int PreviouslySent,
    int ContentVersion,
    EmailCampaignCapacity Capacity,
    bool CapacityOk,
    bool SendingEnabled,
    bool TestCurrent,
    string SenderName,
    string SenderAddress,
    string ReplyTo,
    IReadOnlyList<string> Sample,
    IReadOnlyList<EmailCampaignIssue> Issues,
    bool CanSend,
    string CostStatement,
    DateTimeOffset? ScheduledAt);

public sealed record EmailCampaignRoundRequest(
    string RequestKey,
    string? Mode,
    int? Size,
    bool? All,
    string? ResendScope,
    string? ResendOfRoundId,
    DateTimeOffset? ScheduledAt,
    int ExpectedCount,
    int ContentVersion,
    bool ConfirmTestSeen,
    bool ConfirmNoExtraCost,
    bool ConfirmRepeat);

public sealed record EmailCampaignRecipientRow(
    string Id,
    string RoundId,
    int RoundNumber,
    string Email,
    string Status,
    string? ErrorCode,
    string? ErrorMessage,
    DateTimeOffset? SentAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? ClickedAt,
    DateTimeOffset? UnsubscribedAt,
    int Attempts);

public sealed record EmailCampaignRecipientPage(int Total, int Page, int PageSize, IReadOnlyList<EmailCampaignRecipientRow> Items);

public sealed record EmailCampaignCouponOption(
    string Id,
    string Code,
    string Name,
    string Offer,
    string EffectiveStatus,
    string Applies,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt);

/// <summary>Everything the page needs to know before a campaign is sent: switches, sender identity, allowance and addresses.</summary>
public sealed record EmailCampaignReadiness(
    bool SendingEnabled,
    bool EmailProviderConfigured,
    bool PublicAddressesConfigured,
    string SenderName,
    string SenderAddress,
    string ReplyTo,
    string SupportEmail,
    string BrandName,
    string? FooterCredit,
    EmailCampaignCapacity Capacity,
    string DefaultAudience,
    int SendsPerMinute,
    int ImageMaxKb,
    string SettingsPath);

public sealed record EmailCampaignDnsRecord(string Name, string Check, bool Found, string? Value, string? Advice);

public sealed record EmailCampaignDnsReport(string Domain, DateTimeOffset CheckedAt, IReadOnlyList<EmailCampaignDnsRecord> Records);

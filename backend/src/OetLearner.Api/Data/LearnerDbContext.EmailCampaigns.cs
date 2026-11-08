using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

/// <summary>Admin &gt; Email Campaigns (owner handover V4.0): campaigns, send rounds and the per-person delivery ledger.</summary>
public partial class LearnerDbContext
{
    public DbSet<EmailCampaign> EmailCampaigns => Set<EmailCampaign>();

    public DbSet<EmailCampaignRound> EmailCampaignRounds => Set<EmailCampaignRound>();

    public DbSet<EmailCampaignRecipient> EmailCampaignRecipients => Set<EmailCampaignRecipient>();
}

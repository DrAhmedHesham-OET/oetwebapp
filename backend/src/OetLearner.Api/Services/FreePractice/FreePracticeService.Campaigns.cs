using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

// The campaign manager (owner brief of 11 Nov 2026, section 04 and addendum A): create, schedule, activate, pause, resume, end, and
// edit the policy of a campaign. Every write runs under one advisory lock, is idempotent where a double click can happen, appends to
// the audit trail, and sends nothing to anyone: selecting an audience or activating a campaign never emails or notifies a learner.
public sealed partial class FreePracticeService
{
    private const int AllowanceMin = 1;
    private const int AllowanceMax = 50;

    private static readonly FreePracticeActor SystemActor = new("system", "Scheduler");

    private static string EffectiveState(FreePracticeCampaign c)
        => IsEffectivelyActive(c) ? FreePracticeStates.Active : c.State;

    private static FreePracticeRateCard ToRateCard(FreePracticeCosts.Rates rates)
        => new(rates.Listening, rates.Reading, rates.Writing, rates.SpeakingCard, rates.SpeakingExam);

    private static FreePracticeRateCard ToRateCard(FreePracticePolicyVersion p)
        => new(p.CostListening, p.CostReading, p.CostWriting, p.CostSpeakingCard, p.CostSpeakingExam);

    private static string AudienceExplanation(string audience) => audience switch
    {
        FreePracticeAudience.NewOnly =>
            "New registrations only: learner accounts created at or after the activation time. Earlier accounts do not qualify, even if they never used a previous offer. Anonymous visitors qualify after they sign up.",
        FreePracticeAudience.ExistingOnly =>
            "Existing learners only: learner accounts already registered before the activation time. The cohort is fixed at launch; accounts created later never join this campaign.",
        _ =>
            "Both: every existing learner account at launch, plus every learner who registers while the campaign is active. Staff and anonymous visitors are never granted free practice.",
    };

    private static ApiException Invalid(string code, string message, string field)
        => ApiException.Validation(code, message, [new ApiFieldError(field, code, message)]);

    private static void ValidateAllowance(int allowance)
    {
        if (allowance < AllowanceMin || allowance > AllowanceMax)
        {
            throw Invalid("free_practice_allowance_invalid",
                $"Enter a whole number of free practice units between {AllowanceMin} and {AllowanceMax}.", "allowance");
        }
    }

    /// <summary>The window an administrator chose (requirement 2 of 5 Dec 2026): a day, a week or a month, never a typed number of hours.</summary>
    private static string RequirePeriod(string? period)
    {
        var chosen = period?.Trim().ToLowerInvariant();
        if (!FreePracticePeriod.IsAdminChoice(chosen))
        {
            throw Invalid("free_practice_period_invalid", "Choose how often the allowance applies: per day, per week or per month.", "period");
        }
        return chosen!;
    }

    /// <summary>The period of an edit: the one asked for, otherwise the policy's own (a fixed-length policy keeps its length), otherwise the default.</summary>
    private static string PeriodForEdit(string? requested, FreePracticePolicyVersion? current)
        => requested is not null ? RequirePeriod(requested) : current?.Period ?? DefaultPeriod;

    private static string RequireCohort(string? cohort)
    {
        var chosen = string.IsNullOrWhiteSpace(cohort) ? FreePracticeCohort.Both : cohort.Trim().ToUpperInvariant();
        if (!FreePracticeCohort.IsValid(chosen))
        {
            throw Invalid("free_practice_cohort_invalid", "Choose the default policy, New registrations or Existing learners.", "cohort");
        }
        return chosen;
    }

    /// <summary>A cohort policy only makes sense for a cohort the campaign's audience reaches (a New-only campaign has no existing learners).</summary>
    private static void RequireCohortInAudience(FreePracticeCampaign campaign, string cohort)
    {
        if (cohort != FreePracticeCohort.Both && !FreePracticeRules.CohortsOf(campaign.AudienceChoice).Contains(cohort))
        {
            throw Invalid("free_practice_cohort_not_in_audience",
                $"This campaign's audience ({campaign.AudienceChoice}) never reaches {CohortLabel(cohort).ToLowerInvariant()}, so a policy for them would never apply.", "cohort");
        }
    }

    private static string CohortLabel(string cohort) => cohort switch
    {
        FreePracticeCohort.New => "New registrations",
        FreePracticeCohort.Existing => "Existing learners",
        _ => "Everyone covered (default)",
    };

    /// <summary>"day", "week", "month", or "N hours" for a fixed length that is none of those: for audit trails and admin sentences.</summary>
    private static string DescribePeriod(string period, int hours) => period switch
    {
        FreePracticePeriod.Day => "day",
        FreePracticePeriod.Week => "week",
        FreePracticePeriod.Month => "month",
        _ => hours == 24 ? "day" : hours == 168 ? "week" : $"{hours} hours",
    };

    /// <summary>
    /// The version new windows of <paramref name="cohort"/> start under. The default (BOTH) is the campaign's stored pointer; a cohort's own is its
    /// newest policy still in force, or null when it has none and so uses the default.
    /// </summary>
    private static FreePracticePolicyVersion? SlotCurrent(
        FreePracticeCampaign campaign, IEnumerable<FreePracticePolicyVersion> versions, string cohort)
        => cohort == FreePracticeCohort.Both
            ? versions.FirstOrDefault(v => v.VersionNumber == campaign.CurrentPolicyVersion)
            : versions.Where(v => v.Cohort == cohort && v.RetiredAt is null).MaxBy(v => v.VersionNumber);

    /// <summary>The cohort policies in force, one per cohort.</summary>
    private static IReadOnlyList<FreePracticePolicyVersion> CohortPoliciesInForce(IEnumerable<FreePracticePolicyVersion> versions)
        => versions.Where(v => v.Cohort != FreePracticeCohort.Both && v.RetiredAt is null)
            .GroupBy(v => v.Cohort)
            .Select(g => g.MaxBy(v => v.VersionNumber)!)
            .ToList();

    private static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length > 28 ? slug[..28].TrimEnd('-') : slug;
    }

    private async Task<FreePracticeCampaign> RequireCampaignAsync(LearnerDbContext db, string campaignId, bool track, CancellationToken ct)
    {
        var query = track ? db.FreePracticeCampaigns : db.FreePracticeCampaigns.AsNoTracking();
        return await query.FirstOrDefaultAsync(c => c.Id == campaignId, ct)
               ?? throw ApiException.NotFound("free_practice_campaign_not_found", "That free practice campaign does not exist.");
    }

    private static async Task<bool> AnotherCampaignActiveAsync(LearnerDbContext db, string exceptId, CancellationToken ct)
    {
        var others = await db.FreePracticeCampaigns.AsNoTracking().Where(c => c.Id != exceptId).ToListAsync(ct);
        return others.Any(IsEffectivelyActive);
    }

    // ── Reads ────────────────────────────────────────────────────────────────────

    public async Task<FreePracticeOverview> GetOverviewAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        // Opens a scheduled campaign that is due, and closes one past its end, before the list is read.
        var active = await LoadActiveAsync(db, ct);

        var campaigns = await db.FreePracticeCampaigns.AsNoTracking().OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var versions = await db.FreePracticePolicyVersions.AsNoTracking().ToListAsync(ct);
        var enrolled = await db.FreePracticeEnrolments.AsNoTracking()
            .GroupBy(e => e.CampaignId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var summaries = campaigns.Select(c => ToSummary(
            c,
            versions.Where(v => v.CampaignId == c.Id).ToDictionary(v => v.VersionNumber),
            enrolled.FirstOrDefault(e => e.Id == c.Id)?.Count ?? 0)).ToList();

        return new FreePracticeOverview(
            summaries,
            active?.Campaign.Id,
            ToRateCard(FreePracticeCosts.Live()),
            DefaultAllowance,
            DefaultPeriod,
            AllowanceMin, AllowanceMax,
            clock.GetUtcNow());
    }

    private static FreePracticeCampaignSummary ToSummary(
        FreePracticeCampaign c, IReadOnlyDictionary<int, FreePracticePolicyVersion> policies, int enrolled)
    {
        policies.TryGetValue(c.CurrentPolicyVersion, out var policy);
        return new FreePracticeCampaignSummary(
            c.Id, c.Name, EffectiveState(c), c.AudienceChoice, c.ScheduledStartAt, c.ScheduledEndAt, c.ActivatedAt, c.PausedAt,
            c.EndedAt, c.EndedBy, c.CreatedAt, c.CreatedBy, c.CurrentPolicyVersion,
            policy?.Allowance ?? DefaultAllowance,
            policy?.WindowHours ?? FreePracticePeriod.NominalHours(DefaultPeriod, 24),
            policy?.Period ?? DefaultPeriod,
            CohortPoliciesInForce(policies.Values).Count,
            c.CurrentActivationId, enrolled);
    }

    public async Task<FreePracticeCampaignDetail> GetCampaignAsync(string campaignId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await LoadActiveAsync(db, ct);
        return await BuildDetailAsync(db, campaignId, ct);
    }

    // ── Create / edit ────────────────────────────────────────────────────────────

    public async Task<FreePracticeCampaignDetail> CreateCampaignAsync(
        FreePracticeCampaignCreate request, FreePracticeActor actor, CancellationToken ct)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length < 3 || name.Length > 120)
        {
            throw Invalid("free_practice_name_invalid", "Give the campaign a name of 3 to 120 characters.", "name");
        }
        if (!FreePracticeAudience.IsAdminChoice(request.AudienceChoice))
        {
            throw Invalid("free_practice_audience_invalid",
                "Choose New registrations only, Existing learners only or Both.", "audienceChoice");
        }
        ValidateAllowance(request.Allowance);
        var period = RequirePeriod(request.Period);
        var hours = FreePracticePeriod.NominalHours(period, 24);

        var now = clock.GetUtcNow();
        ValidateSchedule(Utc(request.ScheduledStartAt), Utc(request.ScheduledEndAt), now);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var slug = Slug(name);
        var id = $"fpc-{(slug.Length == 0 ? "campaign" : slug)}-{Guid.NewGuid().ToString("N")[..8]}";
        var campaign = new FreePracticeCampaign
        {
            Id = id,
            Name = name,
            State = FreePracticeStates.Draft,
            Enabled = false,
            AudienceChoice = request.AudienceChoice,
            CurrentPolicyVersion = 1,
            ScheduledStartAt = Utc(request.ScheduledStartAt),
            ScheduledEndAt = Utc(request.ScheduledEndAt),
            CreatedAt = now,
            CreatedBy = Fit(actor.Id, 64),
            UpdatedAt = now,
            UpdatedBy = Fit(actor.Id, 64),
        };
        db.FreePracticeCampaigns.Add(campaign);

        var costs = FreePracticeCosts.Live();
        db.FreePracticePolicyVersions.Add(NewPolicyRow(
            campaign.Id, 1, request.Allowance, period, hours, FreePracticeCohort.Both, costs, now, actor, "admin", "Created with the campaign.", null));

        AddAudit(db, actor, "FreePracticeCampaignCreated", campaign.Id, new
        {
            campaignId = campaign.Id,
            name,
            audience = request.AudienceChoice,
            allowance = request.Allowance,
            period,
            windowHours = hours,
            scheduledStartAt = request.ScheduledStartAt,
            scheduledEndAt = request.ScheduledEndAt,
            notificationsSent = 0,
        }, now);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaign.Id, ct);
    }

    /// <summary>Instants are stored in UTC (Npgsql refuses any other offset), whatever offset a caller sent.</summary>
    private static DateTimeOffset? Utc(DateTimeOffset? value) => value?.ToUniversalTime();

    private static void ValidateSchedule(DateTimeOffset? start, DateTimeOffset? end, DateTimeOffset now)
    {
        if (start is { } s && s <= now)
        {
            throw Invalid("free_practice_schedule_invalid", "A scheduled start must be in the future. To start now use Activate now.", "scheduledStartAt");
        }
        if (end is { } e && e <= (start ?? now))
        {
            throw Invalid("free_practice_schedule_invalid", "The end must be after the start.", "scheduledEndAt");
        }
    }

    private static FreePracticePolicyVersion NewPolicyRow(
        string campaignId, int version, int allowance, string period, int hours, string cohort, FreePracticeCosts.Rates costs,
        DateTimeOffset now, FreePracticeActor actor, string source, string? reason, int? previous)
        => new()
        {
            Id = Fit($"fpv-{campaignId}-{version}", 64),
            CampaignId = campaignId,
            VersionNumber = version,
            Allowance = allowance,
            WindowHours = hours,
            Period = period,
            Cohort = cohort,
            CostListening = costs.Listening,
            CostReading = costs.Reading,
            CostWriting = costs.Writing,
            CostSpeakingCard = costs.SpeakingCard,
            CostSpeakingExam = costs.SpeakingExam,
            EffectiveFrom = now,
            CreatedBy = Fit(actor.Id, 64),
            CreatedByName = Fit(string.IsNullOrWhiteSpace(actor.Name) ? "Admin" : actor.Name, 128),
            CreatedAt = now,
            Source = source,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : Fit(reason.Trim(), 400),
            PreviousVersion = previous,
        };

    public async Task<FreePracticeCampaignDetail> UpdateCampaignAsync(
        string campaignId, FreePracticeCampaignEdit request, FreePracticeActor actor, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var campaign = await RequireCampaignAsync(db, campaignId, track: true, ct);
        var now = clock.GetUtcNow();
        var editable = campaign.State is FreePracticeStates.Draft or FreePracticeStates.Scheduled;
        var running = campaign.State is FreePracticeStates.Active or FreePracticeStates.Paused;
        if (!editable && !running)
        {
            throw ApiException.Conflict("free_practice_campaign_locked", "An ended campaign cannot be edited.");
        }

        var before = new
        {
            name = campaign.Name,
            audience = campaign.AudienceChoice,
            scheduledStartAt = campaign.ScheduledStartAt,
            scheduledEndAt = campaign.ScheduledEndAt,
        };

        if (request.Name is { } newName)
        {
            var trimmed = newName.Trim();
            if (trimmed.Length < 3 || trimmed.Length > 120)
            {
                throw Invalid("free_practice_name_invalid", "Give the campaign a name of 3 to 120 characters.", "name");
            }
            campaign.Name = trimmed;
        }

        if (request.AudienceChoice is { } newAudience && newAudience != campaign.AudienceChoice)
        {
            // The audience is fixed once a campaign has activated: it can never change silently under a live cohort.
            if (!editable)
            {
                throw ApiException.Conflict("free_practice_audience_locked",
                    "The audience cannot change after activation. End this campaign and create a new one to choose a different audience.");
            }
            if (!FreePracticeAudience.IsAdminChoice(newAudience))
            {
                throw Invalid("free_practice_audience_invalid", "Choose New registrations only, Existing learners only or Both.", "audienceChoice");
            }

            // A cohort's own policy would be stranded if its cohort left the audience: remove it first.
            var reachable = FreePracticeRules.CohortsOf(newAudience);
            var stranded = CohortPoliciesInForce(await db.FreePracticePolicyVersions.AsNoTracking()
                    .Where(p => p.CampaignId == campaign.Id).ToListAsync(ct))
                .Where(p => !reachable.Contains(p.Cohort))
                .Select(p => CohortLabel(p.Cohort))
                .ToList();
            if (stranded.Count > 0)
            {
                throw ApiException.Conflict("free_practice_audience_cohort_policy",
                    $"Remove the policy for {string.Join(" and ", stranded)} before changing the audience: the new audience would never reach them.");
            }
            campaign.AudienceChoice = newAudience;
        }

        if (request.ClearScheduledStart || request.ScheduledStartAt is not null)
        {
            if (!editable)
            {
                throw ApiException.Conflict("free_practice_campaign_locked", "The start time cannot change after activation.");
            }
            if (request.ScheduledStartAt is { } newStart && newStart <= now)
            {
                throw Invalid("free_practice_schedule_invalid", "A scheduled start must be in the future. To start now use Activate now.", "scheduledStartAt");
            }
            campaign.ScheduledStartAt = request.ClearScheduledStart ? null : Utc(request.ScheduledStartAt);
            if (campaign.ScheduledStartAt is null && campaign.State == FreePracticeStates.Scheduled)
            {
                campaign.State = FreePracticeStates.Draft;
            }
        }

        if (request.ClearScheduledEnd) campaign.ScheduledEndAt = null;
        else if (request.ScheduledEndAt is not null) campaign.ScheduledEndAt = Utc(request.ScheduledEndAt);

        if (campaign.ScheduledEndAt is { } end && end <= (campaign.ScheduledStartAt ?? now))
        {
            throw Invalid("free_practice_schedule_invalid", "The end must be after the start.", "scheduledEndAt");
        }

        campaign.UpdatedAt = now;
        campaign.UpdatedBy = Fit(actor.Id, 64);
        AddAudit(db, actor, "FreePracticeCampaignEdited", campaign.Id, new
        {
            campaignId = campaign.Id,
            before,
            after = new
            {
                name = campaign.Name,
                audience = campaign.AudienceChoice,
                scheduledStartAt = campaign.ScheduledStartAt,
                scheduledEndAt = campaign.ScheduledEndAt,
            },
            notificationsSent = 0,
        }, now);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaign.Id, ct);
    }

    // ── Activation ───────────────────────────────────────────────────────────────

    public async Task<FreePracticeActivationPreview> PreviewActivationAsync(string campaignId, bool startNow, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var campaign = await RequireCampaignAsync(db, campaignId, track: false, ct);
        var now = clock.GetUtcNow();
        var versions = await db.FreePracticePolicyVersions.AsNoTracking().Where(p => p.CampaignId == campaignId).ToListAsync(ct);
        var policy = versions.FirstOrDefault(p => p.VersionNumber == campaign.CurrentPolicyVersion);

        var activationTime = startNow ? now : campaign.ScheduledStartAt ?? now;
        var existing = await db.Users.AsNoTracking()
            .CountAsync(u => u.Role == ApplicationUserRoles.Learner && u.CreatedAt < activationTime, ct);
        var coversExisting = campaign.AudienceChoice != FreePracticeAudience.NewOnly;
        var newSignups = campaign.AudienceChoice != FreePracticeAudience.ExistingOnly;

        string? conflict = null;
        var openedByThisCall = FreePracticeRules.Transition(campaign.State, startNow ? "activate" : "schedule") is not null;
        if (!openedByThisCall)
        {
            conflict = $"A {campaign.State} campaign cannot be {(startNow ? "activated" : "scheduled")}.";
        }
        else if (await AnotherCampaignActiveAsync(db, campaign.Id, ct))
        {
            conflict = "Another free practice campaign is active. Pause or end it first: only one campaign is active at a time.";
        }
        else if (!startNow && (campaign.ScheduledStartAt is null || campaign.ScheduledStartAt <= now))
        {
            conflict = "Set a start time in the future to schedule this campaign, or choose Activate now.";
        }

        var covered = coversExisting ? existing : 0;
        var effect = startNow
            ? $"Free practice opens immediately. {covered} existing learner account{(covered == 1 ? "" : "s")} {(coversExisting ? "qualify" : "do not qualify")}{(newSignups ? "; learners who register from now on qualify too" : "; learners who register from now on do not")}."
            : $"Nothing changes until {activationTime.UtcDateTime:d MMM yyyy HH:mm} UTC, when free practice opens for the same audience.";

        var notes = new List<string>
        {
            "No email, push or in-app notification is sent when a campaign is created, scheduled or activated.",
            "Paid credits, packages and unlimited access are never touched: free practice is a separate pool taken first.",
            "The audience cannot change after activation. Pause is reversible and mints no new credits; End is final.",
        };
        if (policy is not null && policy.Allowance < policy.CostSpeakingExam)
        {
            notes.Add($"The allowance of {policy.Allowance} is below the {policy.CostSpeakingExam} units a two-card Speaking exam needs, so the exam will always fall to the paid route.");
        }

        var reachable = FreePracticeRules.CohortsOf(campaign.AudienceChoice);
        var own = CohortPoliciesInForce(versions).Where(v => reachable.Contains(v.Cohort)).ToList();
        if (policy is not null)
        {
            notes.Add($"Each learner belongs to one cohort: registered before {activationTime.UtcDateTime:d MMM yyyy HH:mm} UTC is an existing learner, at or after it is a new registration.");
            foreach (var cohort in reachable)
            {
                var slot = own.FirstOrDefault(v => v.Cohort == cohort) ?? policy;
                notes.Add($"{CohortLabel(cohort)}: {slot.Allowance} per {DescribePeriod(slot.Period, slot.WindowHours)}"
                    + (ReferenceEquals(slot, policy) ? " (the default policy)." : "."));
            }
        }

        return new FreePracticeActivationPreview(
            campaign.Id, campaign.Name, campaign.AudienceChoice, AudienceExplanation(campaign.AudienceChoice),
            covered, newSignups, policy?.Allowance ?? DefaultAllowance,
            policy?.WindowHours ?? FreePracticePeriod.NominalHours(DefaultPeriod, 24), policy?.Period ?? DefaultPeriod,
            policy is null ? ToRateCard(FreePracticeCosts.Live()) : ToRateCard(policy),
            activationTime, startNow, effect, conflict, conflict is null, notes);
    }

    public async Task<FreePracticeCampaignDetail> ActivateAsync(
        string campaignId, FreePracticeActivateRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        if (!request.Confirm)
        {
            throw ApiException.Validation("free_practice_confirmation_required", "Confirm the reviewed activation before it is applied.");
        }

        // The weekly campaign and the one-time trial are mutually exclusive (owner specification of 8 Dec 2026), and the weekly one runs only
        // after an explicit owner action: the master switch ON with the mode set to Weekly (legacy).
        if (!FreeTrialMode.IsWeeklyNow)
        {
            throw ApiException.Conflict("free_trial_mode_not_weekly",
                "The weekly campaign is stopped. Switch the master free practice switch ON with the mode set to 'Weekly (legacy)' on the One-time trial tab before activating a weekly campaign.");
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var campaign = await RequireCampaignAsync(db, campaignId, track: true, ct);
        var now = clock.GetUtcNow();

        // Idempotent: a second click on an activation that already happened changes nothing.
        if (request.StartNow && IsEffectivelyActive(campaign))
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return await BuildDetailAsync(db, campaign.Id, ct);
        }

        if (!string.Equals(request.ExpectedAudience, campaign.AudienceChoice, StringComparison.Ordinal))
        {
            throw ApiException.Conflict("free_practice_audience_mismatch",
                "The audience changed after the preview was shown. Review the activation again.");
        }

        var action = request.StartNow ? "activate" : "schedule";
        var target = FreePracticeRules.Transition(campaign.State, action)
            ?? throw ApiException.Conflict("free_practice_invalid_transition",
                $"A {campaign.State} campaign cannot be {(request.StartNow ? "activated" : "scheduled")}.");

        if (request.StartNow && await AnotherCampaignActiveAsync(db, campaign.Id, ct))
        {
            throw ApiException.Conflict("free_practice_another_campaign_active",
                "Another free practice campaign is active. Pause or end it first: only one campaign is active at a time.");
        }

        if (!request.StartNow)
        {
            if (campaign.ScheduledStartAt is not { } start || start <= now)
            {
                throw Invalid("free_practice_schedule_invalid", "Set a start time in the future to schedule this campaign.", "scheduledStartAt");
            }

            campaign.State = target;
            campaign.UpdatedAt = now;
            campaign.UpdatedBy = Fit(actor.Id, 64);
            AddAudit(db, actor, "FreePracticeCampaignScheduled", campaign.Id, new
            {
                campaignId = campaign.Id,
                audience = campaign.AudienceChoice,
                startsAt = start,
                endsAt = campaign.ScheduledEndAt,
                notificationsSent = 0,
            }, now);
        }
        else
        {
            campaign.ScheduledStartAt = null;
            await OpenWaveAsync(db, campaign, now, now, actor, ct);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaign.Id, ct);
    }

    /// <summary>
    /// Opens the campaign's wave at <paramref name="activatedAt"/> (the audience cut-off): enrols the existing cohort in one transaction
    /// when the audience includes it, and records the activation. A scheduled start uses the scheduled instant, not the moment it was noticed.
    /// </summary>
    private async Task OpenWaveAsync(
        LearnerDbContext db, FreePracticeCampaign campaign, DateTimeOffset activatedAt, DateTimeOffset now,
        FreePracticeActor actor, CancellationToken ct)
    {
        var last = await db.FreePracticeActivationWaves
            .Where(w => w.CampaignId == campaign.Id)
            .MaxAsync(w => (int?)w.SequenceNumber, ct) ?? 0;
        var wave = new FreePracticeActivationWave
        {
            Id = NewId("fpwave"),
            CampaignId = campaign.Id,
            SequenceNumber = last + 1,
            ActivatedAt = activatedAt,
            AudienceMode = campaign.AudienceChoice,
            ActivatedBy = Fit(actor.Id, 64),
        };
        db.FreePracticeActivationWaves.Add(wave);

        campaign.State = FreePracticeStates.Active;
        campaign.Enabled = true;
        campaign.CurrentActivationId = wave.Id;
        campaign.ActivatedAt = activatedAt;
        campaign.FirstActivatedAt ??= activatedAt;
        campaign.PausedAt = null;
        campaign.UpdatedAt = now;
        campaign.UpdatedBy = Fit(actor.Id, 64);
        await db.SaveChangesAsync(ct);

        // The cohort of existing accounts is captured once, here. New registrations are never enrolled in advance: they join on first use.
        if (campaign.AudienceChoice != FreePracticeAudience.NewOnly)
        {
            wave.CohortEnrolled = await EnrolExistingLearnersAsync(db, campaign.Id, wave.Id, activatedAt, now, ct);
        }

        AddAudit(db, actor, "FreePracticeCampaignActivated", campaign.Id, new
        {
            campaignId = campaign.Id,
            waveId = wave.Id,
            sequence = wave.SequenceNumber,
            audience = wave.AudienceMode,
            activatedAt,
            cohortEnrolled = wave.CohortEnrolled,
            policyVersion = campaign.CurrentPolicyVersion,
            notificationsSent = 0,
        }, now);
    }

    private static async Task<int> EnrolExistingLearnersAsync(
        LearnerDbContext db, string campaignId, string waveId, DateTimeOffset activatedAt, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            return await db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO ""FreePracticeEnrolments"" (""Id"", ""CampaignId"", ""UserId"", ""FirstWaveId"", ""EnrolledAt"")
                   SELECT 'fpe-' || md5(random()::text || clock_timestamp()::text || u.""Id""), {campaignId}, u.""Id"", {waveId}, {now}
                   FROM ""Users"" u
                   WHERE u.""Role"" = {ApplicationUserRoles.Learner} AND u.""CreatedAt"" < {activatedAt}
                   ON CONFLICT (""CampaignId"", ""UserId"") DO NOTHING", ct);
        }

        var ids = await db.Users.AsNoTracking()
            .Where(u => u.Role == ApplicationUserRoles.Learner && u.CreatedAt < activatedAt)
            .Select(u => u.Id)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            db.FreePracticeEnrolments.Add(new FreePracticeEnrolment
            {
                Id = NewId("fpe"),
                CampaignId = campaignId,
                UserId = id,
                FirstWaveId = waveId,
                EnrolledAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
        return ids.Count;
    }

    /// <summary>Opens a scheduled campaign whose start has passed. Idempotent and race-safe; a failure leaves it scheduled for the next read.</summary>
    private async Task PromoteDueAsync(string campaignId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

            var campaign = await db.FreePracticeCampaigns.FirstOrDefaultAsync(c => c.Id == campaignId, ct);
            var now = clock.GetUtcNow();
            if (campaign is null || campaign.State != FreePracticeStates.Scheduled
                || campaign.ScheduledStartAt is not { } start || start > now)
            {
                return;
            }

            if (await AnotherCampaignActiveAsync(db, campaign.Id, ct))
            {
                logger.LogWarning("Scheduled free practice campaign {CampaignId} is due but another campaign is active; it stays scheduled.", campaign.Id);
                return;
            }

            await OpenWaveAsync(db, campaign, start, now, SystemActor, ct);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Scheduled free practice campaign {CampaignId} could not be opened.", campaignId);
        }
    }

    /// <summary>Closes an active campaign that has passed its scheduled end.</summary>
    private async Task EndDueAsync(string campaignId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

            var campaign = await db.FreePracticeCampaigns.FirstOrDefaultAsync(c => c.Id == campaignId, ct);
            var now = clock.GetUtcNow();
            if (campaign is null || !IsEffectivelyActive(campaign) || campaign.ScheduledEndAt is not { } end || end > now) return;

            await EndCoreAsync(db, campaign, SystemActor, now, "scheduled_end", ct);
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free practice campaign {CampaignId} could not be closed at its scheduled end.", campaignId);
        }
    }

    // ── Pause / resume / end ─────────────────────────────────────────────────────

    public async Task<FreePracticeCampaignDetail> PauseAsync(string campaignId, bool confirm, FreePracticeActor actor, CancellationToken ct)
        => await ChangeStateAsync(campaignId, confirm, actor, "pause", ct);

    public async Task<FreePracticeCampaignDetail> ResumeAsync(string campaignId, bool confirm, FreePracticeActor actor, CancellationToken ct)
        => await ChangeStateAsync(campaignId, confirm, actor, "resume", ct);

    public async Task<FreePracticeCampaignDetail> EndAsync(string campaignId, bool confirm, FreePracticeActor actor, CancellationToken ct)
        => await ChangeStateAsync(campaignId, confirm, actor, "end", ct);

    private async Task<FreePracticeCampaignDetail> ChangeStateAsync(
        string campaignId, bool confirm, FreePracticeActor actor, string action, CancellationToken ct)
    {
        if (!confirm)
        {
            throw ApiException.Validation("free_practice_confirmation_required", "Confirm the change before the campaign is changed.");
        }

        if (action == "resume" && !FreeTrialMode.IsWeeklyNow)
        {
            throw ApiException.Conflict("free_trial_mode_not_weekly",
                "The weekly campaign is stopped. Switch the master free practice switch ON with the mode set to 'Weekly (legacy)' on the One-time trial tab before resuming a weekly campaign.");
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var campaign = await RequireCampaignAsync(db, campaignId, track: true, ct);
        var now = clock.GetUtcNow();
        var current = EffectiveState(campaign);

        // Idempotent: repeating the action a campaign is already in changes nothing, so a double click can never mint or lose anything.
        var already = (action, current) switch
        {
            ("pause", FreePracticeStates.Paused) => true,
            ("resume", FreePracticeStates.Active) => true,
            ("end", FreePracticeStates.Ended) => true,
            _ => false,
        };
        if (!already)
        {
            var target = FreePracticeRules.Transition(current, action)
                ?? throw ApiException.Conflict("free_practice_invalid_transition", $"A {current} campaign cannot be {PastTense(action)}.");

            if (action == "pause")
            {
                // The wave stays open: the same cohort, the same usage and the same 24-hour windows come back on resume.
                campaign.State = target;
                campaign.Enabled = false;
                campaign.PausedAt = now;
                campaign.UpdatedAt = now;
                campaign.UpdatedBy = Fit(actor.Id, 64);
                AddAudit(db, actor, "FreePracticeCampaignPaused", campaign.Id,
                    new { campaignId = campaign.Id, waveId = campaign.CurrentActivationId, pausedAt = now }, now);
            }
            else if (action == "resume")
            {
                if (campaign.ScheduledEndAt is { } end && end <= now)
                {
                    throw ApiException.Conflict("free_practice_past_end", "This campaign has passed its scheduled end and cannot be resumed.");
                }
                if (campaign.CurrentActivationId is null)
                {
                    throw ApiException.Conflict("free_practice_no_wave", "This campaign has no open activation to resume. Create a new campaign.");
                }
                if (await AnotherCampaignActiveAsync(db, campaign.Id, ct))
                {
                    throw ApiException.Conflict("free_practice_another_campaign_active",
                        "Another free practice campaign is active. Pause or end it first: only one campaign is active at a time.");
                }

                campaign.State = target;
                campaign.Enabled = true;
                campaign.PausedAt = null;
                campaign.UpdatedAt = now;
                campaign.UpdatedBy = Fit(actor.Id, 64);
                AddAudit(db, actor, "FreePracticeCampaignResumed", campaign.Id,
                    new { campaignId = campaign.Id, waveId = campaign.CurrentActivationId, resumedAt = now, newCredits = 0 }, now);
            }
            else
            {
                await EndCoreAsync(db, campaign, actor, now, "admin", ct);
            }
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaign.Id, ct);
    }

    private static string PastTense(string action) => action switch
    {
        "pause" => "paused",
        "resume" => "resumed",
        "end" => "ended",
        _ => action,
    };

    private async Task EndCoreAsync(
        LearnerDbContext db, FreePracticeCampaign campaign, FreePracticeActor actor, DateTimeOffset now, string reason, CancellationToken ct)
    {
        var wave = campaign.CurrentActivationId is null
            ? null
            : await db.FreePracticeActivationWaves.FirstOrDefaultAsync(w => w.Id == campaign.CurrentActivationId, ct);
        if (wave is not null && wave.DeactivatedAt is null)
        {
            wave.DeactivatedAt = now;
            wave.DeactivatedBy = Fit(actor.Id, 64);
        }

        campaign.State = FreePracticeStates.Ended;
        campaign.Enabled = false;
        campaign.CurrentActivationId = null;
        campaign.EndedAt = now;
        campaign.EndedBy = Fit(actor.Id, 64);
        campaign.UpdatedAt = now;
        campaign.UpdatedBy = Fit(actor.Id, 64);
        AddAudit(db, actor, "FreePracticeCampaignEnded", campaign.Id,
            new { campaignId = campaign.Id, waveId = wave?.Id, endedAt = now, reason }, now);
    }

    // ── Policy (allowance, window, prices) ───────────────────────────────────────

    public async Task<FreePracticePolicyPreview> PreviewPolicyAsync(
        string campaignId, int allowance, string? period, string? cohort, CancellationToken ct)
    {
        ValidateAllowance(allowance);
        var slotCohort = RequireCohort(cohort);
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var campaign = await RequireCampaignAsync(db, campaignId, track: false, ct);
        RequireCohortInAudience(campaign, slotCohort);
        var versions = await db.FreePracticePolicyVersions.AsNoTracking().Where(p => p.CampaignId == campaignId).ToListAsync(ct);

        // A cohort without a policy of its own is shown against the default it falls back to.
        var own = SlotCurrent(campaign, versions, slotCohort);
        var current = own ?? SlotCurrent(campaign, versions, FreePracticeCohort.Both);
        var newPeriod = PeriodForEdit(period, current);
        var hours = FreePracticePeriod.NominalHours(newPeriod, current?.WindowHours ?? 24);

        var now = clock.GetUtcNow();
        var open = await OpenWindowEndsAsync(db, campaignId, versions, now, ct);
        var live = FreePracticeCosts.Live();
        var costsDiffer = own is not null && (own.CostListening != live.Listening || own.CostReading != live.Reading
            || own.CostWriting != live.Writing || own.CostSpeakingCard != live.SpeakingCard || own.CostSpeakingExam != live.SpeakingExam);
        var changed = own is null || own.Allowance != allowance || own.Period != newPeriod || own.WindowHours != hours || costsDiffer;

        var warnings = new List<string>();
        if (allowance < live.SpeakingExam)
        {
            warnings.Add($"{allowance} units is fewer than the {live.SpeakingExam} a two-card Speaking exam needs: the exam will always fall to the paid route.");
        }
        if (allowance < live.Writing)
        {
            warnings.Add($"{allowance} units is fewer than the {live.Writing} a Writing letter needs: letters will always fall to the paid route.");
        }
        if (costsDiffer)
        {
            warnings.Add("The website credit prices have changed since this version was saved. Saving adopts the current prices "
                + $"(Listening {live.Listening}, Reading {live.Reading}, Writing {live.Writing}, Speaking card {live.SpeakingCard}).");
        }
        if (own is not null && allowance > own.Allowance)
        {
            warnings.Add("Raising the allowance gives every eligible learner more free practice from their next window: watch the AI cost on the diagnostics.");
        }
        if (slotCohort == FreePracticeCohort.Both)
        {
            var reachable = FreePracticeRules.CohortsOf(campaign.AudienceChoice);
            var withOwn = CohortPoliciesInForce(versions).Where(v => reachable.Contains(v.Cohort)).Select(v => CohortLabel(v.Cohort)).ToList();
            if (withOwn.Count > 0)
            {
                warnings.Add($"{string.Join(" and ", withOwn)} {(withOwn.Count == 1 ? "has" : "have")} a policy of their own, so this default only applies to learners without one.");
            }
        }
        if (newPeriod == FreePracticePeriod.Hours)
        {
            warnings.Add("This policy keeps the earlier fixed-length rule: the wait starts when the allowance is used up. Choose a day, week or month for a rolling window from each learner's first use.");
        }

        var who = slotCohort == FreePracticeCohort.Both ? "every learner without a policy of their own" : CohortLabel(slotCohort).ToLowerInvariant();
        var treatment = open.Count == 0
            ? $"Applies from now. No window is open, so the next window of {who} starts under the new policy."
            : $"Applies to NEW windows of {who} from now. {open.Count} window{(open.Count == 1 ? " is" : "s are")} already open across the campaign and keep the policy they started under until they end"
              + $" (the last one ends {open.Max():d MMM yyyy HH:mm} UTC). Nobody is charged retroactively, locked out or given extra units.";

        return new FreePracticePolicyPreview(
            slotCohort, own is not null, current?.VersionNumber ?? campaign.CurrentPolicyVersion,
            current?.Allowance ?? DefaultAllowance, current?.Period ?? DefaultPeriod,
            current?.WindowHours ?? FreePracticePeriod.NominalHours(DefaultPeriod, 24),
            allowance, newPeriod, hours, changed, now, open.Count, open.Count == 0 ? null : open.Max(), treatment, warnings);
    }

    public async Task<FreePracticeCampaignDetail> UpdatePolicyAsync(
        string campaignId, FreePracticePolicyEdit request, FreePracticeActor actor, CancellationToken ct)
    {
        if (!request.Confirm)
        {
            throw ApiException.Validation("free_practice_confirmation_required", "Confirm the policy change before it is saved.");
        }
        ValidateAllowance(request.Allowance);
        var slotCohort = RequireCohort(request.Cohort);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var campaign = await RequireCampaignAsync(db, campaignId, track: true, ct);
        if (campaign.State == FreePracticeStates.Ended)
        {
            throw ApiException.Conflict("free_practice_campaign_locked", "An ended campaign's policy cannot be changed.");
        }
        RequireCohortInAudience(campaign, slotCohort);

        var versions = await db.FreePracticePolicyVersions.Where(p => p.CampaignId == campaignId).ToListAsync(ct);
        var own = SlotCurrent(campaign, versions, slotCohort);
        var basis = own ?? SlotCurrent(campaign, versions, FreePracticeCohort.Both);
        var period = PeriodForEdit(request.Period, basis);
        var hours = FreePracticePeriod.NominalHours(period, basis?.WindowHours ?? 24);

        var live = FreePracticeCosts.Live();
        var costsSame = own is not null && own.CostListening == live.Listening && own.CostReading == live.Reading
            && own.CostWriting == live.Writing && own.CostSpeakingCard == live.SpeakingCard && own.CostSpeakingExam == live.SpeakingExam;
        if (own is not null && own.Allowance == request.Allowance && own.Period == period && own.WindowHours == hours && costsSame)
        {
            throw ApiException.Conflict("free_practice_policy_unchanged", "Nothing to save: the policy already has these values.");
        }

        var now = clock.GetUtcNow();
        var next = (versions.Count == 0 ? 0 : versions.Max(v => v.VersionNumber)) + 1;
        db.FreePracticePolicyVersions.Add(NewPolicyRow(
            campaignId, next, request.Allowance, period, hours, slotCohort, live, now, actor, "admin", request.Reason, own?.VersionNumber));
        if (slotCohort == FreePracticeCohort.Both) campaign.CurrentPolicyVersion = next;
        campaign.UpdatedAt = now;
        campaign.UpdatedBy = Fit(actor.Id, 64);

        AddAudit(db, actor, "FreePracticePolicyChanged", campaignId, new
        {
            campaignId,
            cohort = slotCohort,
            fromVersion = own?.VersionNumber,
            toVersion = next,
            before = own is null ? null : new { allowance = own.Allowance, period = own.Period, windowHours = own.WindowHours },
            after = new { allowance = request.Allowance, period, windowHours = hours },
            effectiveFrom = now,
            existingWindows = "keep the policy they started under",
            reason = request.Reason,
        }, now);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaignId, ct);
    }

    public async Task<FreePracticeCampaignDetail> RollbackPolicyAsync(
        string campaignId, int toVersion, string? reason, bool confirm, FreePracticeActor actor, CancellationToken ct)
    {
        if (!confirm)
        {
            throw ApiException.Validation("free_practice_confirmation_required", "Confirm the rollback before it is saved.");
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var campaign = await RequireCampaignAsync(db, campaignId, track: true, ct);
        if (campaign.State == FreePracticeStates.Ended)
        {
            throw ApiException.Conflict("free_practice_campaign_locked", "An ended campaign's policy cannot be changed.");
        }

        var versions = await db.FreePracticePolicyVersions.Where(p => p.CampaignId == campaignId).ToListAsync(ct);
        var target = versions.FirstOrDefault(v => v.VersionNumber == toVersion)
            ?? throw ApiException.NotFound("free_practice_policy_not_found", "That policy version does not exist.");

        // A rollback stays inside the target's own cohort: it restores that cohort's values, never another's.
        var current = SlotCurrent(campaign, versions, target.Cohort);
        if (current is not null && current.VersionNumber == target.VersionNumber)
        {
            throw ApiException.Conflict("free_practice_policy_unchanged", "That version is already the current policy.");
        }

        // A rollback is a NEW immutable version that copies the old values, so the history only ever grows.
        var now = clock.GetUtcNow();
        var next = versions.Max(v => v.VersionNumber) + 1;
        db.FreePracticePolicyVersions.Add(new FreePracticePolicyVersion
        {
            Id = Fit($"fpv-{campaignId}-{next}", 64),
            CampaignId = campaignId,
            VersionNumber = next,
            Allowance = target.Allowance,
            WindowHours = target.WindowHours,
            Period = target.Period,
            Cohort = target.Cohort,
            CostListening = target.CostListening,
            CostReading = target.CostReading,
            CostWriting = target.CostWriting,
            CostSpeakingCard = target.CostSpeakingCard,
            CostSpeakingExam = target.CostSpeakingExam,
            EffectiveFrom = now,
            CreatedBy = Fit(actor.Id, 64),
            CreatedByName = Fit(string.IsNullOrWhiteSpace(actor.Name) ? "Admin" : actor.Name, 128),
            CreatedAt = now,
            Source = "rollback",
            Reason = string.IsNullOrWhiteSpace(reason) ? $"Rolled back to version {target.VersionNumber}." : Fit(reason.Trim(), 400),
            PreviousVersion = current?.VersionNumber,
        });
        if (target.Cohort == FreePracticeCohort.Both) campaign.CurrentPolicyVersion = next;
        campaign.UpdatedAt = now;
        campaign.UpdatedBy = Fit(actor.Id, 64);

        AddAudit(db, actor, "FreePracticePolicyRolledBack", campaignId, new
        {
            campaignId,
            cohort = target.Cohort,
            fromVersion = current?.VersionNumber,
            copiedFromVersion = target.VersionNumber,
            toVersion = next,
            allowance = target.Allowance,
            period = target.Period,
            windowHours = target.WindowHours,
            effectiveFrom = now,
        }, now);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaignId, ct);
    }

    public async Task<FreePracticeCampaignDetail> RemoveCohortPolicyAsync(
        string campaignId, FreePracticePolicyRemove request, FreePracticeActor actor, CancellationToken ct)
    {
        if (!request.Confirm)
        {
            throw ApiException.Validation("free_practice_confirmation_required", "Confirm the removal before it is saved.");
        }
        var slotCohort = RequireCohort(request.Cohort);
        if (slotCohort == FreePracticeCohort.Both)
        {
            throw Invalid("free_practice_default_policy_required",
                "The default policy cannot be removed: every campaign needs one. Edit it instead.", "cohort");
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var campaign = await RequireCampaignAsync(db, campaignId, track: true, ct);
        if (campaign.State == FreePracticeStates.Ended)
        {
            throw ApiException.Conflict("free_practice_campaign_locked", "An ended campaign's policy cannot be changed.");
        }

        // Idempotent: a second click finds nothing in force and changes nothing.
        var inForce = await db.FreePracticePolicyVersions
            .Where(p => p.CampaignId == campaignId && p.Cohort == slotCohort && p.RetiredAt == null)
            .ToListAsync(ct);
        if (inForce.Count > 0)
        {
            var now = clock.GetUtcNow();
            var removed = inForce.MaxBy(v => v.VersionNumber)!;
            foreach (var row in inForce) row.RetiredAt = now;
            campaign.UpdatedAt = now;
            campaign.UpdatedBy = Fit(actor.Id, 64);

            AddAudit(db, actor, "FreePracticeCohortPolicyRemoved", campaignId, new
            {
                campaignId,
                cohort = slotCohort,
                removedVersion = removed.VersionNumber,
                allowance = removed.Allowance,
                period = removed.Period,
                effectiveFrom = now,
                existingWindows = "keep the policy they started under",
                reason = request.Reason,
            }, now);

            await db.SaveChangesAsync(ct);
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaignId, ct);
    }

    /// <summary>When each open window of the campaign ends (a cooldown overrides the normal refresh time).</summary>
    private static async Task<List<DateTimeOffset>> OpenWindowEndsAsync(
        LearnerDbContext db, string campaignId, IReadOnlyCollection<FreePracticePolicyVersion> versions,
        DateTimeOffset now, CancellationToken ct)
    {
        var windows = await db.FreePracticeWindows.AsNoTracking()
            .Where(w => w.CampaignId == campaignId)
            .Select(w => new { w.PolicyVersion, w.WindowStartedAt, w.CooldownUntil })
            .ToListAsync(ct);

        var byVersion = versions.ToDictionary(v => v.VersionNumber);
        var ends = new List<DateTimeOffset>();
        foreach (var w in windows)
        {
            var end = WindowEnd(new WindowRow(string.Empty, string.Empty, w.PolicyVersion, w.WindowStartedAt, 0, w.CooldownUntil), byVersion);
            if (end > now) ends.Add(end);
        }
        return ends;
    }
}

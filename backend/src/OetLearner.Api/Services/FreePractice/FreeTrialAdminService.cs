using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

public sealed record FreeTrialControlRequest(
    bool? Master, string? Mode, string? StartsAt, string? EndsAt, int? Allocation, string? Reason, bool Confirm, string? ConfirmText);
public sealed record FreeTrialReviewAction(string? Reason, bool Confirm);
public sealed record FreeTrialLinkRequest(string Other, string? Note);
public sealed record FreeTrialAdjustRequest(int Delta, string Reason, bool Confirm);
public sealed record FreeTrialContentAdd(string Skill, string ProfessionId, string ContentId, int? SortOrder, bool Approve);
public sealed record FreeTrialContentEdit(int? SortOrder, bool? Active, bool? QualityApproved);

public sealed record FreeTrialAdminAccountRow(
    string UserId, string DisplayName, string MaskedEmail, string Status, string? ReasonCodes, int Allocated, int Balance,
    int Reserved, int Spent, DateTimeOffset CreatedAt, DateTimeOffset? GrantedAt, DateTimeOffset? ReviewedAt, string? ReviewedByName,
    string? GrantSource, bool DeviceCleared, string? OverrideAction, DateTimeOffset? ExpiresAt = null);

public sealed record FreeTrialAdminLinkedAccount(string UserId, string DisplayName, string MaskedEmail, string Source, string? TrialStatus, bool UsedWeeklyFreePractice, bool PaidAccess);

/// <summary>A device association of the account: counts and dates only. The identifier itself is never shown (it is stored hashed).</summary>
public sealed record FreeTrialAdminDevice(string Kind, bool ClaimDevice, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, int SeenCount, int OtherAccounts);

/// <summary>What the saved policy and any override say about the account today (the protections - verified email, VPN, device - are separate).</summary>
public sealed record FreeTrialAdminEligibility(
    bool Eligible, IReadOnlyList<string> Reasons, IReadOnlyList<string> ReasonLabels,
    IReadOnlyList<string> ActivePaid, IReadOnlyList<string> PastPaid, bool WeeklyUsed, bool WeeklyEnrolled, bool SampleUser,
    string? OverrideAction, int PolicyVersion);

public sealed record FreeTrialAdminAccountDetail(
    string UserId, string DisplayName, string MaskedEmail, DateTimeOffset RegisteredAt, bool EmailVerified,
    FreeTrialAdminAccountRow? Account,
    FreeTrialAdminEligibility Eligibility,
    JsonElement? Evidence,
    string? ReviewNote,
    IReadOnlyList<FreeTrialAdminLinkedAccount> Linked,
    IReadOnlyList<FreeTrialAdminDevice> Devices,
    IReadOnlyList<FreeTrialLedgerEntry> Ledger,
    IReadOnlyList<FreeTrialReservation> Reservations,
    IReadOnlyList<FreeTrialEvent> Events);

/// <summary>
/// Admin side of the one-time trial (Admin > Marketing > Free practice campaign > One-time trial): the master switch and schedule, the
/// eligibility policy, overrides, accounts, bulk actions, the curated catalogue, analytics, the legacy reconciliation, the audit and the export. Every write is audited with actor, reason and time,
/// none ever allocates a wallet twice, and none reads or writes a paid balance or entitlement.
/// </summary>
public sealed partial class FreeTrialAdminService(
    LearnerDbContext db,
    ITunableStore tunableStore,
    IFreePracticeService freePractice,
    IFreeTrialService trial,
    IRuntimeSettingsProvider runtimeSettings,
    ILogger<FreeTrialAdminService> logger,
    TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return string.Empty;
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        var local = email[..at];
        var shown = local.Length <= 2 ? local[..1] : local[..2];
        return $"{shown}***{email[at..]}";
    }

    private void Audit(FreePracticeActor actor, string action, string resourceId, object details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = clock.GetUtcNow(),
            ActorId = FreeTrialService.Fit(actor.Id, 64),
            ActorName = FreeTrialService.Fit(string.IsNullOrWhiteSpace(actor.Name) ? "Admin" : actor.Name, 128),
            Action = action,
            ResourceType = "FreeTrial",
            ResourceId = FreeTrialService.Fit(resourceId, 64),
            Details = JsonSerializer.Serialize(details, Json),
        });

    private static string RequireReason(string? reason)
    {
        var value = reason?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length < 3)
            throw ApiException.Validation("free_trial_reason_required", "Give a short reason for this change; it is kept in the audit trail.");
        return FreeTrialService.Fit(value, 400);
    }

    private static void RequireConfirm(bool confirm)
    {
        if (!confirm) throw ApiException.Validation("free_trial_confirmation_required", "Confirm the change before it is applied.");
    }

    // ── Overview, mode and configuration ─────────────────────────────────────────────────────────────────────

    public async Task<object> GetOverviewAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var counts = await db.FreeTrialAccounts.AsNoTracking()
            .GroupBy(a => a.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        var activeCampaign = (await db.FreePracticeCampaigns.AsNoTracking()
                .Where(c => c.State == FreePracticeStates.Active || c.Enabled).ToListAsync(ct))
            .FirstOrDefault(FreePracticeService.IsEffectivelyActive);
        var catalog = await db.FreeTrialContentItems.AsNoTracking()
            .Where(i => i.Active && i.QualityApproved)
            .GroupBy(i => new { i.Skill, i.ProfessionId })
            .Select(g => new { g.Key.Skill, g.Key.ProfessionId, Count = g.Count() })
            .ToListAsync(ct);

        var policy = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);
        return new
        {
            master = Tunables.FreeTrialMaster.Value,
            mode = Tunables.FreeTrialMode.Value,
            effectiveMode = FreeTrialMode.Effective(now),
            live = FreeTrialMode.IsOneTime(now),
            startsAt = Tunables.FreeTrialStartsAt.Value,
            endsAt = Tunables.FreeTrialEndsAt.Value,
            activatedAt = Tunables.FreeTrialActivatedAt.Value,
            policy = new { policy.Version, policy.Saved, policy.Preset, policy.SavedAt },
            config = new
            {
                allocation = Tunables.FreeTrialAllocation.Value,
                creditStep = FreeTrialMode.CreditStep,
                costs = FreeTrialMode.Skills.ToDictionary(s => s, FreeTrialMode.CostOf),
                lowBalanceThreshold = Tunables.FreeTrialLowBalanceThreshold.Value,
                catalogMax = FreeTrialMode.Skills.ToDictionary(s => s, FreeTrialMode.CatalogMax),
                activeMinutes = FreeTrialMode.Skills.ToDictionary(s => s, FreeTrialMode.ActiveMinutes),
                settleAbandonedHours = Tunables.FreeTrialSettleAbandonedHours.Value,
                retryLimit = Tunables.FreeTrialRetryLimit.Value,
                requireVerifiedEmail = Tunables.FreeTrialRequireVerifiedEmail.Value,
                blockDisposableEmail = Tunables.FreeTrialBlockDisposableEmail.Value,
                ipWindowDays = Tunables.FreeTrialIpWindowDays.Value,
                deviceReview = Tunables.FreeTrialDeviceReview.Value,
                vpnRestriction = Tunables.FreeTrialVpnRestriction.Value,
                bulkMax = Tunables.FreeTrialBulkMax.Value,
                reevaluateMinutes = Tunables.FreeTrialReevaluateMinutes.Value,
                deviceLinkRetentionDays = Tunables.FreeTrialDeviceLinkRetentionDays.Value,
                upgradeUrl = Tunables.FreeTrialUpgradeUrl.Value,
                supportUrl = Tunables.FreeTrialSupportUrl.Value,
                promoTitle = Tunables.FreeTrialPromoTitle.Value,
                promoText = Tunables.FreeTrialPromoText.Value,
                promoStartsAt = Tunables.FreeTrialPromoStartsAt.Value,
                promoEndsAt = Tunables.FreeTrialPromoEndsAt.Value,
                promoLive = FreeTrialMode.LivePromo(now) is not null,
                publicBanner = Tunables.FreeTrialPublicBanner.Value,
                eventRetentionDays = Tunables.FreeTrialEventRetentionDays.Value,
            },
            counts = FreeTrialStatuses.All.ToDictionary(s => s, s => counts.FirstOrDefault(c => c.Status == s)?.Count ?? 0),
            weeklyCampaign = activeCampaign is null ? null : new { activeCampaign.Id, activeCampaign.Name, activeCampaign.State },
            catalog,
        };
    }

    private async Task SetTunableAsync(string key, string? value, FreePracticeActor actor, DateTimeOffset now, CancellationToken ct)
    {
        var definition = TunableRegistry.Find(key) ?? throw new InvalidOperationException($"Unknown tunable {key}.");
        var row = await db.AdminTunables.FirstOrDefaultAsync(x => x.Key == key, ct);
        var previous = row?.ValueJson;
        if (string.IsNullOrWhiteSpace(value))
        {
            if (row is not null) db.AdminTunables.Remove(row);
        }
        else
        {
            var problem = definition.Validate(value.Trim());
            if (problem is not null) throw ApiException.Validation("tunable_invalid", $"{definition.Label}: {problem}");
            if (row is null)
            {
                row = new AdminTunable { Key = key };
                db.AdminTunables.Add(row);
            }
            row.ValueJson = value.Trim();
            row.UpdatedBy = FreeTrialService.Fit(actor.Name, 128);
            row.UpdatedAt = now;
        }
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            ActorId = FreeTrialService.Fit(actor.Id, 64),
            ActorName = FreeTrialService.Fit(actor.Name, 128),
            Action = string.IsNullOrWhiteSpace(value) ? "TunableReset" : "TunableUpdated",
            ResourceType = "Tunable",
            ResourceId = FreeTrialService.Fit(key, 64),
            Details = JsonSerializer.Serialize(new { key, previous, value }, Json),
            OccurredAt = now,
        });
    }

    // ── Legacy reconciliation ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// What happens to the weekly campaign's learners: anyone who used free practice counts as redeemed; an enrolment that was never used
    /// qualifies for the trial unless the account has (or had) paid access. Unused weekly credits are not carried over and paid credits are never touched.
    /// </summary>
    public async Task<object> GetLegacyReconciliationAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var enrolled = await db.FreePracticeEnrolments.AsNoTracking().Select(e => e.UserId).Distinct().ToListAsync(ct);
        var used = (await db.FreePracticeUsages.AsNoTracking()
                .Where(u => u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed)
                .Select(u => u.UserId).Distinct().ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var paidUsers = (await db.Subscriptions.AsNoTracking()
                .Where(s => s.Status != SubscriptionStatus.Pending && s.Status != SubscriptionStatus.Trial)
                .Select(s => s.UserId).Distinct().ToListAsync(ct))
            .Concat(await db.PaymentTransactions.AsNoTracking()
                .Where(p => p.Status == "completed" && p.Amount > 0).Select(p => p.LearnerUserId).Distinct().ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var windows = await db.FreePracticeWindows.AsNoTracking()
            .Select(w => new { w.UserId, w.UsedCount, w.CooldownUntil, w.WindowStartedAt }).ToListAsync(ct);

        var unusedEnrolments = enrolled.Where(u => !used.Contains(u)).ToList();
        return new
        {
            enrolledAccounts = enrolled.Count,
            usedFreePractice = used.Count,
            unusedEnrolments = unusedEnrolments.Count,
            unusedEnrolmentsQualifying = unusedEnrolments.Count(u => !paidUsers.Contains(u)),
            unusedEnrolmentsWithPaidAccess = unusedEnrolments.Count(u => paidUsers.Contains(u)),
            openWeeklyWindows = windows.Count(w => w.CooldownUntil is null || w.CooldownUntil > now),
            rule = "Weekly credits left in an open window are not carried over. A learner who used weekly free practice sees 'Free Trial Already Redeemed'; an unused enrolment qualifies for the one-time trial only without prior use or paid access. Paid credits are never touched.",
            generatedAt = now,
        };
    }

    /// <summary>
    /// Applies the reconciliation: the active weekly campaign (if any) is paused so its open windows grant nothing more, and a snapshot of the
    /// numbers is written to the audit trail. No legacy row, paid balance or paid credit is changed or deleted.
    /// </summary>
    public async Task<object> ApplyReconciliationAsync(FreeTrialReviewAction request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var snapshot = await GetLegacyReconciliationAsync(ct);
        var active = (await db.FreePracticeCampaigns.AsNoTracking()
                .Where(c => c.State == FreePracticeStates.Active || c.Enabled).ToListAsync(ct))
            .FirstOrDefault(FreePracticeService.IsEffectivelyActive);
        if (active is not null) await freePractice.PauseAsync(active.Id, true, actor, ct);
        Audit(actor, "FreeTrialLegacyReconciled", "legacy", new { reason, pausedCampaign = active?.Id, snapshot });
        await db.SaveChangesAsync(ct);
        return new { pausedCampaign = active?.Id, snapshot };
    }

    // ── Review queue ─────────────────────────────────────────────────────────────────────────────────────────

    private IQueryable<FreeTrialAccount> Filter(string? status, string? search, List<string>? matchedUserIds, string? grantSource = null)
    {
        var query = db.FreeTrialAccounts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && status != "all") query = query.Where(a => a.Status == status);
        if (!string.IsNullOrWhiteSpace(grantSource) && grantSource != "all") query = query.Where(a => a.GrantSource == grantSource);
        if (matchedUserIds is not null) query = query.Where(a => matchedUserIds.Contains(a.UserId));
        return query;
    }

    private async Task<List<string>?> MatchUsersAsync(string? search, CancellationToken ct)
    {
        var term = search?.Trim();
        if (string.IsNullOrEmpty(term)) return null;
        var lower = term.ToLowerInvariant();
        return await db.Users.AsNoTracking()
            .Where(u => u.Id == term || u.Email.ToLower().Contains(lower) || u.DisplayName.ToLower().Contains(lower))
            .Select(u => u.Id).Take(500).ToListAsync(ct);
    }

    public async Task<object> ListAccountsAsync(string? status, string? reason, string? search, string? grantSource, int skip, int take, CancellationToken ct)
    {
        take = Math.Clamp(take <= 0 ? 50 : take, 1, 200);
        skip = Math.Max(0, skip);
        var query = Filter(status, search, await MatchUsersAsync(search, ct), grantSource);
        if (!string.IsNullOrWhiteSpace(reason)) query = query.Where(a => a.ReasonCodes != null && a.ReasonCodes.Contains(reason.Trim()));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.CreatedAt).Skip(skip).Take(take).ToListAsync(ct);
        return new { total, skip, take, items = await ToRowsAsync(rows, ct) };
    }

    private async Task<List<FreeTrialAdminAccountRow>> ToRowsAsync(List<FreeTrialAccount> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.UserId).ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email }).ToDictionaryAsync(u => u.Id, StringComparer.Ordinal, ct);
        var overrides = (await db.FreeTrialOverrides.AsNoTracking().Where(o => o.UserId != null && ids.Contains(o.UserId))
                .Select(o => new { o.UserId, o.Action }).ToListAsync(ct))
            .GroupBy(o => o.UserId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Any(o => o.Action == FreeTrialOverride.Deny) ? FreeTrialOverride.Deny : g.First().Action, StringComparer.Ordinal);
        return rows.Select(r =>
        {
            users.TryGetValue(r.UserId, out var u);
            return new FreeTrialAdminAccountRow(r.UserId, u?.DisplayName ?? "(deleted)", MaskEmail(u?.Email), r.Status, r.ReasonCodes,
                r.Allocated, r.Balance, r.Reserved, r.Spent, r.CreatedAt, r.GrantedAt, r.ReviewedAt, r.ReviewedByName,
                r.GrantSource, r.DeviceCleared, overrides.GetValueOrDefault(r.UserId), r.ExpiresAt);
        }).ToList();
    }

    private async Task<string> ResolveUserIdAsync(string userIdOrEmail, CancellationToken ct)
    {
        var term = userIdOrEmail?.Trim() ?? string.Empty;
        if (term.Length == 0) throw ApiException.Validation("free_trial_account_required", "Enter an account id or email address.");
        var lower = term.ToLowerInvariant();
        var id = await db.Users.AsNoTracking()
            .Where(u => u.Id == term || u.Email.ToLower() == lower)
            .Select(u => u.Id).FirstOrDefaultAsync(ct);
        return id ?? throw ApiException.NotFound("free_trial_account_not_found", "No account matches that id or email address.");
    }

    public async Task<FreeTrialAdminAccountDetail> GetAccountAsync(string userIdOrEmail, CancellationToken ct)
    {
        var userId = await ResolveUserIdAsync(userIdOrEmail, ct);
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.DisplayName, u.Email, u.CreatedAt, u.AuthAccountId }).FirstAsync(ct);
        var verified = user.AuthAccountId != null
            && await db.ApplicationUserAccounts.AsNoTracking().AnyAsync(a => a.Id == user.AuthAccountId && a.EmailVerifiedAt != null, ct);
        var account = await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
        var row = account is null ? null : (await ToRowsAsync([account], ct))[0];

        var linkedIds = new HashSet<string>(await FreeTrialService.LinkedUserIdsAsync(db, userId, ct), StringComparer.Ordinal);
        var sources = linkedIds.ToDictionary(id => id, _ => "admin_link", StringComparer.Ordinal);
        JsonElement? evidence = null;
        if (!string.IsNullOrWhiteSpace(account?.EvidenceJson))
        {
            using var doc = JsonDocument.Parse(account!.EvidenceJson);
            evidence = doc.RootElement.Clone();
            foreach (var prop in doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array))
            {
                foreach (var item in prop.Value.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String))
                {
                    var other = item.GetString()!;
                    if (sources.TryAdd(other, prop.Name)) linkedIds.Add(other);
                }
            }
        }

        var now = clock.GetUtcNow();
        var linked = new List<FreeTrialAdminLinkedAccount>();
        foreach (var other in linkedIds.Take(50))
        {
            var otherUser = await db.Users.AsNoTracking().Where(u => u.Id == other).Select(u => new { u.DisplayName, u.Email }).FirstOrDefaultAsync(ct);
            var trialStatus = await db.FreeTrialAccounts.AsNoTracking().Where(a => a.UserId == other).Select(a => a.Status).FirstOrDefaultAsync(ct);
            linked.Add(new FreeTrialAdminLinkedAccount(other, otherUser?.DisplayName ?? "(deleted)", MaskEmail(otherUser?.Email), sources[other], trialStatus,
                await FreeTrialService.HasUsedWeeklyFreePracticeAsync(db, other, ct),
                await FreeTrialService.HasPaidHistoryAsync(db, other, now, ct)));
        }

        var links = await db.FreeTrialDeviceLinks.AsNoTracking().Where(l => l.UserId == userId).OrderByDescending(l => l.LastSeenAt).Take(50).ToListAsync(ct);
        var devices = new List<FreeTrialAdminDevice>();
        foreach (var link in links)
        {
            var others = await db.FreeTrialDeviceLinks.AsNoTracking().CountAsync(x => x.Kind == link.Kind && x.Hash == link.Hash && x.UserId != userId, ct);
            devices.Add(new FreeTrialAdminDevice(link.Kind, link.Claim, link.FirstSeenAt, link.LastSeenAt, link.SeenCount, others));
        }

        var eligibility = await EligibilityOfAsync(userId, user.Email, now, ct);
        var ledger = await db.FreeTrialLedgerEntries.AsNoTracking().Where(e => e.UserId == userId).OrderByDescending(e => e.CreatedAt).Take(100).ToListAsync(ct);
        var holds = await db.FreeTrialReservations.AsNoTracking().Where(r => r.UserId == userId).OrderByDescending(r => r.CreatedAt).Take(50).ToListAsync(ct);
        var events = await db.FreeTrialEvents.AsNoTracking().Where(e => e.UserId == userId).OrderByDescending(e => e.CreatedAt).Take(50).ToListAsync(ct);
        return new FreeTrialAdminAccountDetail(
            userId, user.DisplayName, MaskEmail(user.Email), user.CreatedAt, verified, row, eligibility, evidence, account?.ReviewNote,
            linked, devices, ledger, holds, events);
    }

    private static readonly string[] ExportHeaders =
    [
        "user_id", "display_name", "masked_email", "status", "reason_codes", "allocated", "balance", "reserved", "spent",
        "created_at_utc", "granted_at_utc", "reviewed_at_utc", "reviewed_by", "grant_source", "override",
    ];

    private async Task<List<FreeTrialAdminAccountRow>> ExportRowsAsync(string? status, string? reason, string? search, string? grantSource, CancellationToken ct)
    {
        var query = Filter(status, search, await MatchUsersAsync(search, ct), grantSource);
        if (!string.IsNullOrWhiteSpace(reason)) query = query.Where(a => a.ReasonCodes != null && a.ReasonCodes.Contains(reason.Trim()));
        return await ToRowsAsync(await query.OrderByDescending(a => a.CreatedAt).Take(20_000).ToListAsync(ct), ct);
    }

    /// <summary>The review-queue export as an Excel workbook (masked emails only, same columns as the CSV), with an "Export info" sheet.</summary>
    public async Task<byte[]> ExportXlsxAsync(string? status, string? reason, string? search, string? grantSource, CancellationToken ct)
    {
        var rows = await ExportRowsAsync(status, reason, search, grantSource, ct);
        var data = rows.Select(r => new object?[]
        {
            r.UserId, r.DisplayName, r.MaskedEmail, r.Status, r.ReasonCodes ?? string.Empty, r.Allocated, r.Balance, r.Reserved, r.Spent,
            r.CreatedAt.UtcDateTime.ToString("O"), r.GrantedAt?.UtcDateTime.ToString("O") ?? string.Empty,
            r.ReviewedAt?.UtcDateTime.ToString("O") ?? string.Empty, r.ReviewedByName ?? string.Empty,
            r.GrantSource ?? string.Empty, r.OverrideAction ?? string.Empty,
        });
        var info = new List<object?[]>
        {
            new object?[] { "report", "Free practice trial accounts" },
            new object?[] { "generated_at_utc", clock.GetUtcNow().UtcDateTime.ToString("O") },
            new object?[] { "status_filter", status ?? "all" },
            new object?[] { "reason_filter", reason ?? "all" },
            new object?[] { "grant_source_filter", grantSource ?? "all" },
            new object?[] { "search", search ?? string.Empty },
            new object?[] { "rows", rows.Count },
            new object?[] { "privacy", "Emails are masked. Raw network addresses, device ids and fingerprints are never stored." },
        };
        return OetLearner.Api.Services.Marketing.MarketingExportWriter.XlsxRows(ExportHeaders, data, info);
    }

    public async Task<string> ExportCsvAsync(string? status, string? reason, string? search, string? grantSource, CancellationToken ct)
    {
        var rows = await ExportRowsAsync(status, reason, search, grantSource, ct);
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(",", ExportHeaders));
        foreach (var r in rows)
        {
            csv.AppendLine(string.Join(",", new[]
            {
                r.UserId, r.DisplayName, r.MaskedEmail, r.Status, r.ReasonCodes ?? string.Empty,
                r.Allocated.ToString(CultureInfo.InvariantCulture), r.Balance.ToString(CultureInfo.InvariantCulture),
                r.Reserved.ToString(CultureInfo.InvariantCulture), r.Spent.ToString(CultureInfo.InvariantCulture),
                r.CreatedAt.UtcDateTime.ToString("O"), r.GrantedAt?.UtcDateTime.ToString("O") ?? string.Empty,
                r.ReviewedAt?.UtcDateTime.ToString("O") ?? string.Empty, r.ReviewedByName ?? string.Empty,
                r.GrantSource ?? string.Empty, r.OverrideAction ?? string.Empty,
            }.Select(Csv)));
        }
        return csv.ToString();
    }

    private static string Csv(string value)
    {
        // Spreadsheet formula injection: a cell that starts like a formula is quoted with a leading apostrophe.
        var v = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        const string quote = "\"";
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? quote + v.Replace(quote, quote + quote) + quote : v;
    }

    // ── Review actions (each audited; none allocates twice; none touches paid access) ─────────────────────────

    private async Task<(FreeTrialAccount Account, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? Tx)> LockAccountAsync(string userId, CancellationToken ct)
    {
        var tx = await FreeTrialService.BeginLockedAsync(db, userId, ct);
        var account = await db.FreeTrialAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (account is null)
        {
            if (tx is not null) await tx.DisposeAsync();
            throw ApiException.NotFound("free_trial_not_claimed", "This account has no free trial record yet.");
        }
        return (account, tx);
    }

    public async Task<FreeTrialAdminAccountDetail> ApproveAsync(string userId, FreeTrialReviewAction request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var now = clock.GetUtcNow();
        var (account, tx) = await LockAccountAsync(userId, ct);
        await using (tx)
        {
            if (account.Status is not (FreeTrialStatuses.PendingReview or FreeTrialStatuses.Denied))
                throw ApiException.Conflict("free_trial_not_reviewable", $"Only a trial under review or denied can be approved (this one is {account.Status}).");
            var previous = account.Status;
            var reasons = account.ReasonCodes ?? string.Empty;
            if (reasons.Contains(FreeTrialReasons.OverrideDeny, StringComparison.Ordinal))
                throw ApiException.Conflict("free_trial_override_deny", "This account is disabled by a deny override. Remove the override first (Overrides tab or the account's Enable button).");
            // A device match support finds to be false: the account is exempt from the same-device checks from now on (audited).
            var deviceCleared = reasons.Contains(FreeTrialReasons.SharedDevice, StringComparison.Ordinal);
            if (deviceCleared) account.DeviceCleared = true;
            if (account.Allocated == 0)
            {
                FreeTrialService.Allocate(db, account, now, actor, FreeTrialGrantSources.Admin);
            }
            else
            {
                // A wallet that was granted before keeps exactly what it had: approval never allocates a second time.
                account.Status = FreeTrialStatuses.Granted;
                account.UpdatedAt = now;
            }
            account.ReviewedAt = now;
            account.ReviewedBy = FreeTrialService.Fit(actor.Id, 64);
            account.ReviewedByName = FreeTrialService.Fit(actor.Name, 128);
            account.ReviewNote = reason;
            FreeTrialService.AddEvent(db, userId, "review_approved", reason, null, null, now);
            if (deviceCleared) FreeTrialService.AddEvent(db, userId, "device_cleared", reason, null, null, now);
            Audit(actor, "FreeTrialApproved", userId, new { userId, previous, reason, allocated = account.Allocated, deviceCleared });
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
        return await GetAccountAsync(userId, ct);
    }

    public async Task<FreeTrialAdminAccountDetail> DenyAsync(string userId, FreeTrialReviewAction request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var now = clock.GetUtcNow();
        var (account, tx) = await LockAccountAsync(userId, ct);
        await using (tx)
        {
            if (account.Status is not (FreeTrialStatuses.PendingReview or FreeTrialStatuses.Granted))
                throw ApiException.Conflict("free_trial_not_deniable", $"Only a trial under review or granted can be denied (this one is {account.Status}).");
            var previous = account.Status;
            account.Status = FreeTrialStatuses.Denied;
            account.UpdatedAt = now;
            account.ReviewedAt = now;
            account.ReviewedBy = FreeTrialService.Fit(actor.Id, 64);
            account.ReviewedByName = FreeTrialService.Fit(actor.Name, 128);
            account.ReviewNote = reason;
            FreeTrialService.AddEvent(db, userId, "review_denied", reason, null, null, now);
            Audit(actor, "FreeTrialDenied", userId, new { userId, previous, reason, balance = account.Balance });
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
        return await GetAccountAsync(userId, ct);
    }

    public async Task<FreeTrialAdminAccountDetail> LinkAsync(string userId, FreeTrialLinkRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        var note = RequireReason(request.Note);
        var other = await ResolveUserIdAsync(request.Other, ct);
        if (other == userId) throw ApiException.Validation("free_trial_link_self", "An account cannot be linked to itself.");
        var exists = await db.FreeTrialAccountLinks.AnyAsync(l =>
            (l.UserId == userId && l.LinkedUserId == other) || (l.UserId == other && l.LinkedUserId == userId), ct);
        if (!exists)
        {
            var now = clock.GetUtcNow();
            db.FreeTrialAccountLinks.Add(new FreeTrialAccountLink
            {
                Id = FreeTrialService.NewId("ftl"),
                UserId = userId,
                LinkedUserId = other,
                Note = note,
                CreatedBy = FreeTrialService.Fit(actor.Id, 64),
                CreatedByName = FreeTrialService.Fit(actor.Name, 128),
                CreatedAt = now,
            });
            FreeTrialService.AddEvent(db, userId, "link_added", other, null, null, now);
            Audit(actor, "FreeTrialAccountsLinked", userId, new { userId, linkedUserId = other, note });
            await db.SaveChangesAsync(ct);
        }
        return await GetAccountAsync(userId, ct);
    }

    public async Task<FreeTrialAdminAccountDetail> UnlinkAsync(string userId, string otherUserId, string? reason, FreePracticeActor actor, CancellationToken ct)
    {
        var why = RequireReason(reason);
        var rows = await db.FreeTrialAccountLinks.Where(l =>
            (l.UserId == userId && l.LinkedUserId == otherUserId) || (l.UserId == otherUserId && l.LinkedUserId == userId)).ToListAsync(ct);
        if (rows.Count > 0)
        {
            db.FreeTrialAccountLinks.RemoveRange(rows);
            FreeTrialService.AddEvent(db, userId, "link_removed", otherUserId, null, null, clock.GetUtcNow());
            Audit(actor, "FreeTrialAccountsUnlinked", userId, new { userId, linkedUserId = otherUserId, reason = why });
            await db.SaveChangesAsync(ct);
        }
        return await GetAccountAsync(userId, ct);
    }

    /// <summary>The rules of one wallet adjustment, shared by the single and the bulk action. Null when it is allowed.</summary>
    internal static string? CheckAdjustment(FreeTrialAccount account, int delta)
    {
        if (delta == 0 || delta % FreeTrialMode.CreditStep != 0)
            return $"Enter credits in steps of {FreeTrialMode.CreditStep} (for example {FreeTrialMode.CreditStep} to add or -{FreeTrialMode.CreditStep} to remove).";
        if (Math.Abs(delta) > 10_000) return "At most 10000 credits can be changed in one adjustment.";
        if (account.Allocated <= 0) return "Only a wallet that was granted can be adjusted.";
        if (delta < 0 && -delta > account.Balance) return $"At most {account.Balance} spendable credits can be removed.";
        // A wallet never drops to nothing allocated: that would look like "never granted" and break the one-grant record. Disable the account instead.
        if (delta < 0 && account.Allocated + delta <= 0) return "That would remove every credit the account was ever given. Disable the account instead (its balance is then kept but cannot be used).";
        return null;
    }

    internal static void ApplyAdjustment(LearnerDbContext db, FreeTrialAccount account, int delta, string reason, FreePracticeActor actor, DateTimeOffset now)
    {
        // The welcome allocation itself is never reset or repeated: an adjustment is its own ledger row and moves the balance and the total together.
        account.Balance += delta;
        account.Allocated += delta;
        account.UpdatedAt = now;
        FreeTrialService.AddLedger(db, account, FreeTrialLedgerKinds.Adjustment, Math.Abs(delta), null,
            $"adjust:{Guid.NewGuid():N}", (delta > 0 ? "add: " : "remove: ") + reason, actor, now);
        FreeTrialService.AddEvent(db, account.UserId, "adjustment", $"{delta}", null, null, now);
    }

    /// <summary>
    /// An explicit adjustment of one granted wallet, in steps of 100 credits. A positive delta adds credits, a negative delta removes spendable
    /// credits (never below 0, never more than the spendable balance). It is its own audited ledger entry and never touches the welcome allocation.
    /// </summary>
    public async Task<FreeTrialAdminAccountDetail> AdjustAsync(string userId, FreeTrialAdjustRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var now = clock.GetUtcNow();
        var (account, tx) = await LockAccountAsync(userId, ct);
        await using (tx)
        {
            var problem = CheckAdjustment(account, request.Delta);
            if (problem is not null) throw ApiException.Validation("free_trial_adjust_invalid", problem);
            ApplyAdjustment(db, account, request.Delta, reason, actor, now);
            Audit(actor, "FreeTrialAdjusted", userId, new { userId, delta = request.Delta, reason, balanceAfter = account.Balance });
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
        return await GetAccountAsync(userId, ct);
    }

    // ── Analytics ────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<object> GetAnalyticsAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days <= 0 ? 30 : days, 1, 3650);
        var now = clock.GetUtcNow();
        var since = now.AddDays(-days);

        var accounts = await db.FreeTrialAccounts.AsNoTracking()
            .Select(a => new { a.UserId, a.Status, a.Allocated, a.Spent, a.Reserved, a.GrantedAt, a.CreatedAt }).ToListAsync(ct);
        var granted = accounts.Where(a => a.Allocated > 0).ToList();
        var usedUsers = await db.FreeTrialReservations.AsNoTracking()
            .Where(r => r.Status != FreeTrialReservationStatuses.Refunded).Select(r => r.UserId).Distinct().ToListAsync(ct);
        var holds = await db.FreeTrialReservations.AsNoTracking()
            .Select(r => new { r.Skill, r.Status, r.Units, r.UserId }).ToListAsync(ct);
        var bySkill = holds.GroupBy(r => new { r.Skill, r.Status })
            .Select(g => new { g.Key.Skill, g.Key.Status, Units = g.Sum(r => r.Units), Attempts = g.Count(), Users = g.Select(r => r.UserId).Distinct().Count() })
            .ToList();
        var totals = await db.FreeTrialEvents.AsNoTracking().GroupBy(e => e.Kind).Select(g => new { Kind = g.Key, Total = g.Count() }).ToListAsync(ct);
        var recents = await db.FreeTrialEvents.AsNoTracking().Where(e => e.CreatedAt >= since)
            .GroupBy(e => e.Kind).Select(g => new { Kind = g.Key, Total = g.Count() }).ToListAsync(ct);
        var eventCounts = totals.ToDictionary(t => t.Kind, t => new
        {
            total = t.Total,
            recent = recents.FirstOrDefault(r => r.Kind == t.Kind)?.Total ?? 0,
        });

        // Paid conversion: granted trials whose account bought (or was given) paid access after the trial was granted.
        var grantedIds = granted.Select(a => a.UserId).ToList();
        var paidAfter = new HashSet<string>(StringComparer.Ordinal);
        if (grantedIds.Count > 0)
        {
            var grantTimes = granted.Where(a => a.GrantedAt is not null).ToDictionary(a => a.UserId, a => a.GrantedAt!.Value, StringComparer.Ordinal);
            foreach (var chunk in grantedIds.Chunk(1000))
            {
                var subs = await db.Subscriptions.AsNoTracking()
                    .Where(s => chunk.Contains(s.UserId) && s.Status != SubscriptionStatus.Pending && s.Status != SubscriptionStatus.Trial)
                    .Select(s => new { s.UserId, s.StartedAt }).ToListAsync(ct);
                foreach (var s in subs.Where(s => grantTimes.TryGetValue(s.UserId, out var at) && s.StartedAt >= at)) paidAfter.Add(s.UserId);
                var pays = await db.PaymentTransactions.AsNoTracking()
                    .Where(p => chunk.Contains(p.LearnerUserId) && p.Status == "completed" && p.Amount > 0)
                    .Select(p => new { p.LearnerUserId, p.CreatedAt }).ToListAsync(ct);
                foreach (var p in pays.Where(p => grantTimes.TryGetValue(p.LearnerUserId, out var at) && p.CreatedAt >= at)) paidAfter.Add(p.LearnerUserId);
            }
        }

        // Closeout 11 Dec 2026 (root cause, do not guess): every failed claim security check with the provider's own redacted error codes
        // (Detail holds identifiers such as invalid-input-secret or http_500, never a token, key or address), so the cause of a 503 is read, not assumed.
        var claimChecks = await db.FreeTrialEvents.AsNoTracking().Where(e => e.Kind.StartsWith("claim_check_"))
            .GroupBy(e => new { e.Kind, e.Detail })
            .Select(g => new { g.Key.Kind, ProviderCodes = g.Key.Detail, Total = g.Count(), Recent = g.Count(e => e.CreatedAt >= since), LastAt = g.Max(e => e.CreatedAt) })
            .OrderByDescending(g => g.LastAt).Take(30).ToListAsync(ct);

        int Count(string kind) => eventCounts.TryGetValue(kind, out var c) ? c.total : 0;
        int Recent(string kind) => eventCounts.TryGetValue(kind, out var c) ? c.recent : 0;
        var blockedKinds = eventCounts.Keys.Where(k => k.StartsWith("blocked_", StringComparison.Ordinal) || k.StartsWith("consume_refused", StringComparison.Ordinal)
            || k is "claim_denied" or "vpn_detected").ToList();

        return new
        {
            days,
            trialsGranted = granted.Count,
            trialsGrantedRecent = granted.Count(a => a.GrantedAt >= since),
            trialsUsed = usedUsers.Count,
            trialsExhausted = granted.Count(a => a.Spent >= a.Allocated && a.Reserved == 0),
            creditsAllocated = granted.Sum(a => a.Allocated),
            creditsSpent = granted.Sum(a => a.Spent),
            creditsReserved = granted.Sum(a => a.Reserved),
            bySkill = FreeTrialMode.Skills.Select(skill => new
            {
                skill,
                settledCredits = bySkill.Where(b => b.Skill == skill && b.Status == FreeTrialReservationStatuses.Settled).Sum(b => b.Units),
                reservedCredits = bySkill.Where(b => b.Skill == skill && b.Status == FreeTrialReservationStatuses.Reserved).Sum(b => b.Units),
                refundedCredits = bySkill.Where(b => b.Skill == skill && b.Status == FreeTrialReservationStatuses.Refunded).Sum(b => b.Units),
                attempts = bySkill.Where(b => b.Skill == skill && b.Status != FreeTrialReservationStatuses.Refunded).Sum(b => b.Attempts),
                uniqueUsers = holds.Where(h => h.Skill == skill && h.Status != FreeTrialReservationStatuses.Refunded).Select(h => h.UserId).Distinct().Count(),
            }).ToList(),
            uniqueUsers = usedUsers.Count,
            blockedAttempts = blockedKinds.Sum(Count),
            blockedAttemptsRecent = blockedKinds.Sum(Recent),
            vpnEvents = Count("vpn_detected"),
            vpnEventsRecent = Recent("vpn_detected"),
            pendingReviews = accounts.Count(a => a.Status == FreeTrialStatuses.PendingReview),
            upgradeClicks = Count("upgrade_click"),
            upgradeClicksRecent = Recent("upgrade_click"),
            paidConversions = paidAfter.Count,
            paidConversionRate = granted.Count == 0 ? 0 : Math.Round(100.0 * paidAfter.Count / granted.Count, 1),
            events = eventCounts,
            claimChecks,
            generatedAt = now,
        };
    }

    // ── Curated catalogue ────────────────────────────────────────────────────────────────────────────────────

    private static string RequireSkill(string? skill)
    {
        var value = skill?.Trim().ToLowerInvariant() ?? string.Empty;
        return FreeTrialMode.Skills.Contains(value)
            ? value
            : throw ApiException.Validation("free_trial_skill_invalid", "The skill is listening, reading, writing or speaking.");
    }

    public async Task<object> ListContentAsync(string? skill, string? professionId, CancellationToken ct)
    {
        var query = db.FreeTrialContentItems.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(skill)) query = query.Where(i => i.Skill == skill.Trim().ToLower());
        if (!string.IsNullOrWhiteSpace(professionId)) query = query.Where(i => i.ProfessionId == professionId.Trim() || i.ProfessionId == "all");
        var rows = await query.OrderBy(i => i.Skill).ThenBy(i => i.ProfessionId).ThenBy(i => i.SortOrder).ToListAsync(ct);
        var live = (await FreeTrialService.FilterPublishedAsync(db, rows, ct)).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return new
        {
            items = rows.Select(r => new
            {
                r.Id, r.Skill, r.ProfessionId, r.ContentId, r.Title, r.SortOrder, r.Active, r.QualityApproved,
                r.ApprovedByName, r.ApprovedAt, published = live.Contains(r.Id), url = FreeTrialMode.LearnerUrl(r.Skill, r.ContentId),
            }),
            limits = FreeTrialMode.Skills.ToDictionary(s => s, FreeTrialMode.CatalogMax),
            costs = FreeTrialMode.Skills.ToDictionary(s => s, FreeTrialMode.CostOf),
        };
    }

    /// <summary>Published content an admin can add: candidate-visible Listening/Reading papers, published Writing tasks and Speaking cards of the profession.</summary>
    public async Task<object> SearchContentAsync(string skill, string? professionId, string? query, CancellationToken ct)
    {
        skill = RequireSkill(skill);
        var term = (query ?? string.Empty).Trim().ToLowerInvariant();
        var profession = professionId?.Trim();
        switch (skill)
        {
            case FreePracticeSkills.Listening:
            case FreePracticeSkills.Reading:
            {
                var q = db.ContentPapers.AsNoTracking()
                    .Where(p => p.SubtestCode == skill && p.Status == ContentStatus.Published && p.CandidateVisible);
                if (term.Length > 0) q = q.Where(p => p.Title.ToLower().Contains(term) || p.Id == term);
                return await q.OrderBy(p => p.Title).Take(40)
                    .Select(p => new { contentId = p.Id, title = p.Title, professionId = p.AppliesToAllProfessions ? "all" : p.ProfessionId })
                    .ToListAsync(ct);
            }
            case FreePracticeSkills.Writing:
            {
                var q = db.WritingScenarios.AsNoTracking().Where(s => s.Status == "published");
                if (!string.IsNullOrWhiteSpace(profession) && profession != "all") q = q.Where(s => s.Profession.ToLower() == profession.ToLower());
                if (term.Length > 0) q = q.Where(s => s.Title.ToLower().Contains(term));
                return (await q.OrderBy(s => s.Title).Take(40).Select(s => new { s.Id, s.Title, s.Profession }).ToListAsync(ct))
                    .Select(s => new { contentId = s.Id.ToString("D"), title = s.Title, professionId = s.Profession });
            }
            default:
            {
                var q = db.RolePlayCards.AsNoTracking().Where(c => c.Status == ContentStatus.Published);
                if (!string.IsNullOrWhiteSpace(profession) && profession != "all") q = q.Where(c => c.ProfessionId == profession);
                if (term.Length > 0) q = q.Where(c => c.ScenarioTitle.ToLower().Contains(term) || c.Id == term);
                return await q.OrderBy(c => c.ScenarioTitle).Take(40)
                    .Select(c => new { contentId = c.Id, title = c.ScenarioTitle, professionId = c.ProfessionId })
                    .ToListAsync(ct);
            }
        }
    }

    public async Task<object> AddContentAsync(FreeTrialContentAdd request, FreePracticeActor actor, CancellationToken ct)
    {
        var skill = RequireSkill(request.Skill);
        var profession = (request.ProfessionId ?? string.Empty).Trim();
        if (profession.Length == 0) throw ApiException.Validation("free_trial_profession_required", "Choose a profession (or 'all' for Listening and Reading).");
        var contentId = FreeTrialService.NormalizeContentId(skill, request.ContentId ?? string.Empty);
        if (contentId.Length == 0) throw ApiException.Validation("free_trial_content_required", "Choose the content to add.");

        string title;
        switch (skill)
        {
            case FreePracticeSkills.Listening:
            case FreePracticeSkills.Reading:
            {
                var paper = await db.ContentPapers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == contentId, ct)
                    ?? throw ApiException.NotFound("free_trial_content_not_found", "That paper does not exist.");
                if (!string.Equals(paper.SubtestCode, skill, StringComparison.OrdinalIgnoreCase))
                    throw ApiException.Validation("free_trial_content_skill", $"That paper is a {paper.SubtestCode} paper, not {skill}.");
                if (paper.Status != ContentStatus.Published || !paper.CandidateVisible)
                    throw ApiException.Validation("free_trial_content_unpublished", "Only a published, candidate-visible paper can be offered (premium, Tutor Book and Mock Examination Centre papers are not).");
                title = paper.Title;
                break;
            }
            case FreePracticeSkills.Writing:
            {
                if (profession == "all") throw ApiException.Validation("free_trial_profession_required", "Writing tasks are offered per profession.");
                var scenario = Guid.TryParse(contentId, out var id)
                    ? await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
                    : null;
                if (scenario is null) throw ApiException.NotFound("free_trial_content_not_found", "That Writing task does not exist.");
                if (scenario.Status != "published") throw ApiException.Validation("free_trial_content_unpublished", "Only a published Writing task can be offered.");
                if (!string.Equals(scenario.Profession, profession, StringComparison.OrdinalIgnoreCase))
                    throw ApiException.Validation("free_trial_content_profession", $"That Writing task is for {scenario.Profession}, not {profession}.");
                title = scenario.Title;
                break;
            }
            default:
            {
                if (profession == "all") throw ApiException.Validation("free_trial_profession_required", "Speaking cards are offered per profession.");
                var card = await db.RolePlayCards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == contentId, ct)
                    ?? throw ApiException.NotFound("free_trial_content_not_found", "That Speaking card does not exist.");
                if (card.Status != ContentStatus.Published) throw ApiException.Validation("free_trial_content_unpublished", "Only a published Speaking card can be offered.");
                if (!string.Equals(card.ProfessionId, profession, StringComparison.OrdinalIgnoreCase))
                    throw ApiException.Validation("free_trial_content_profession", $"That Speaking card is for {card.ProfessionId}, not {profession}.");
                title = card.ScenarioTitle;
                break;
            }
        }

        if (await db.FreeTrialContentItems.AnyAsync(i => i.Skill == skill && i.ProfessionId == profession && i.ContentId == contentId, ct))
            throw ApiException.Conflict("free_trial_content_exists", "That item is already in the Free Practice Centre for this profession.");
        if (request.Approve) await EnsureRoomAsync(skill, profession, null, ct);

        var now = clock.GetUtcNow();
        var next = await db.FreeTrialContentItems.Where(i => i.Skill == skill && i.ProfessionId == profession).Select(i => (int?)i.SortOrder).MaxAsync(ct) ?? 0;
        var item = new FreeTrialContentItem
        {
            Id = FreeTrialService.NewId("ftc"),
            Skill = skill,
            ProfessionId = FreeTrialService.Fit(profession, 64),
            ContentId = FreeTrialService.Fit(contentId, 64),
            Title = FreeTrialService.Fit(title, 300),
            SortOrder = request.SortOrder ?? next + 1,
            Active = true,
            QualityApproved = request.Approve,
            ApprovedBy = request.Approve ? FreeTrialService.Fit(actor.Id, 64) : null,
            ApprovedByName = request.Approve ? FreeTrialService.Fit(actor.Name, 128) : null,
            ApprovedAt = request.Approve ? now : null,
            CreatedBy = FreeTrialService.Fit(actor.Id, 64),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.FreeTrialContentItems.Add(item);
        Audit(actor, "FreeTrialContentAdded", item.Id, new { item.Skill, item.ProfessionId, item.ContentId, item.Title, item.QualityApproved });
        await db.SaveChangesAsync(ct);
        return item;
    }

    /// <summary>The catalogue cap per skill and profession (6 Listening, 6 Reading, 4 Writing, 4 Speaking by default), counted on live, approved items.</summary>
    private async Task EnsureRoomAsync(string skill, string profession, string? exceptId, CancellationToken ct)
    {
        var count = await db.FreeTrialContentItems.CountAsync(i => i.Skill == skill && i.ProfessionId == profession && i.Active && i.QualityApproved && i.Id != exceptId, ct);
        var max = FreeTrialMode.CatalogMax(skill);
        if (count >= max)
            throw ApiException.Conflict("free_trial_content_full", $"The Free Practice Centre already lists {max} approved {skill} items for {profession}. Deactivate one first.");
    }

    public async Task<object> UpdateContentAsync(string id, FreeTrialContentEdit request, FreePracticeActor actor, CancellationToken ct)
    {
        var item = await db.FreeTrialContentItems.FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw ApiException.NotFound("free_trial_content_not_found", "That catalogue item does not exist.");
        var now = clock.GetUtcNow();
        var before = new { item.SortOrder, item.Active, item.QualityApproved };
        var becomesLive = (request.Active ?? item.Active) && (request.QualityApproved ?? item.QualityApproved);
        if (becomesLive && !(item.Active && item.QualityApproved)) await EnsureRoomAsync(item.Skill, item.ProfessionId, item.Id, ct);

        if (request.SortOrder is { } order) item.SortOrder = Math.Clamp(order, 0, 10_000);
        if (request.Active is { } active) item.Active = active;
        if (request.QualityApproved is { } approved && approved != item.QualityApproved)
        {
            item.QualityApproved = approved;
            item.ApprovedBy = approved ? FreeTrialService.Fit(actor.Id, 64) : null;
            item.ApprovedByName = approved ? FreeTrialService.Fit(actor.Name, 128) : null;
            item.ApprovedAt = approved ? now : null;
        }
        item.UpdatedAt = now;
        Audit(actor, "FreeTrialContentUpdated", item.Id, new { before, after = new { item.SortOrder, item.Active, item.QualityApproved } });
        await db.SaveChangesAsync(ct);
        return item;
    }

    public async Task DeleteContentAsync(string id, FreePracticeActor actor, CancellationToken ct)
    {
        var item = await db.FreeTrialContentItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return;
        db.FreeTrialContentItems.Remove(item);
        Audit(actor, "FreeTrialContentRemoved", item.Id, new { item.Skill, item.ProfessionId, item.ContentId, item.Title });
        await db.SaveChangesAsync(ct);
    }
}

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

/// <summary>How a freeze ended: the candidate pressed Resume, the maximum period ran out, or an administrator ended it.</summary>
public enum FreezeResumeKind
{
    Learner,
    Automatic,
    Admin
}

public static class PausedEntitlementKinds
{
    public const string Subscription = "subscription";
    public const string SubscriptionItem = "subscription_item";
    public const string CreditLot = "credit_lot";
    public const string CreditAccount = "credit_account";
    public const string CreditLedger = "credit_ledger";
    public const string CompanionAccess = "companion_access";
    public const string LoginAccess = "login_access";
}

public static class PausedEntitlementStates
{
    public const string Paused = "paused";
    public const string Restored = "restored";
    public const string Skipped = "skipped";
    public const string Superseded = "superseded";
}

/// <summary>
/// One time-limited entitlement paused by a freeze. This is the audit record: it keeps the exact validity that was left at
/// the freeze start (<see cref="RemainingTicks"/>), what the column held while frozen and, after the resume, the expiry the
/// entitlement was restored to. Each entitlement has its own clock, so a 360-day course and 108-day credits stay separate.
/// </summary>
public sealed class PausedEntitlement
{
    public string Kind { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;

    /// <summary>True for bookkeeping clocks the candidate never sees (the sign-in access period).</summary>
    public bool Internal { get; set; }

    /// <summary>Subscription status before the freeze (null for every other kind).</summary>
    public string? PreviousStatus { get; set; }

    /// <summary>True when the entitlement had no expiry: it is blocked while frozen but there is no clock to save.</summary>
    public bool Unlimited { get; set; }

    public DateTimeOffset? PreviousExpiresAt { get; set; }

    /// <summary>Exact validity left (after it starts) when the freeze began, in 100 ns ticks.</summary>
    public long RemainingTicks { get; set; }

    public long RemainingSeconds { get; set; }

    /// <summary>For an entitlement that had not started yet: how long after the freeze start it was due to start.</summary>
    public long StartOffsetTicks { get; set; }

    public DateTimeOffset PausedAt { get; set; }

    /// <summary>The value written to the expiry column while frozen: never earlier than the automatic resume plus the validity, so nothing lapses.</summary>
    public DateTimeOffset? PausedExpiresAt { get; set; }

    public DateTimeOffset? PausedStartsAt { get; set; }

    /// <summary>True when the entitlement was bought or granted while the freeze was already running.</summary>
    public bool AddedDuringFreeze { get; set; }

    public string State { get; set; } = PausedEntitlementStates.Paused;
    public string? SkipReason { get; set; }
    public DateTimeOffset? RestoredAt { get; set; }
    public DateTimeOffset? RestoredExpiresAt { get; set; }
}

/// <summary>What a freeze would pause right now (read only), used for the self-service eligibility rules.</summary>
public sealed record FreezePausePreview(
    string Kind,
    string EntityId,
    string Label,
    bool Internal,
    SubscriptionStatus? Status,
    string? PlanCode,
    bool Unlimited,
    DateTimeOffset? ExpiresAt,
    long RemainingTicks);

public sealed record FreezeResumeResult(bool Changed, AccountFreezeRecord? Record);

/// <summary>
/// The one place that turns an account freeze into a real pause of every time-limited entitlement, and back.
///
/// <para>Pause: for each entitlement with validity left (course packages, add-ons, practice-credit lots, credit-ledger grants,
/// Sami access and the sign-in access period) the exact remaining validity is saved on the freeze record and the clock is
/// parked at "automatic resume + remaining", so it cannot lapse however long the freeze lasts (the automatic resume is at
/// most 365 days away). Course packages also move to <see cref="SubscriptionStatus.Frozen"/>, which the entitlement resolver
/// treats as no paid access. Balances, counters, attempts and scores are never touched.</para>
///
/// <para>Resume: every entitlement gets <c>resume time + the saved remaining validity</c>, an absolute value, so retries,
/// double clicks and concurrent requests can never extend anything twice.</para>
///
/// <para>Purchases made while frozen are paused too (<see cref="ReconcileActiveFreezeAsync"/>): their validity starts at the
/// resume. <see cref="PauseAsync"/> and <see cref="ResumeAsync"/> do not call SaveChanges: the caller owns the transaction.</para>
/// </summary>
public sealed class AccountFreezePauser
{
    public const int MaxFreezeDays = 365;

    private const double ToleranceSeconds = 1.0;

    private readonly LearnerDbContext db;
    private readonly TimeProvider clock;
    private readonly NotificationService? notifications;

    public AccountFreezePauser(LearnerDbContext db, TimeProvider? clock = null, NotificationService? notifications = null)
    {
        this.db = db;
        this.clock = clock ?? TimeProvider.System;
        this.notifications = notifications;
    }

    // ── Static helpers ───────────────────────────────────────────────────────────────────────

    public static List<PausedEntitlement> ReadSnapshot(string? json)
        => JsonSupport.Deserialize(json, new List<PausedEntitlement>());

    /// <summary>The scheduled automatic resume. Records made before the real-pause release keep their schedule in EndedAt.</summary>
    public static DateTimeOffset ResolveAutoResumeAt(AccountFreezeRecord record, DateTimeOffset startedAt)
        => record.AutoResumeAt ?? record.EndedAt ?? startedAt.AddDays(MaxFreezeDays);

    public static Task<bool> IsAccountFrozenAsync(LearnerDbContext db, string userId, CancellationToken ct)
        => db.AccountFreezeRecords.AsNoTracking()
            .AnyAsync(r => r.UserId == userId && r.IsCurrent && r.Status == FreezeStatus.Active, ct);

    /// <summary>Which of these learners are inside a running freeze (study nudges and reminders are not sent to them).</summary>
    public static async Task<HashSet<string>> ActiveFreezeUserIdsAsync(
        LearnerDbContext db, IReadOnlyCollection<string> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var ids = userIds.ToList();
        var frozen = await db.AccountFreezeRecords.AsNoTracking()
            .Where(r => r.Status == FreezeStatus.Active && ids.Contains(r.UserId))
            .Select(r => r.UserId)
            .ToListAsync(ct);
        return new HashSet<string>(frozen, StringComparer.Ordinal);
    }

    // ── Public operations ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Pauses (or tops up the pause of) every entitlement of the freeze's learner. Idempotent: an entitlement that is
    /// already in the snapshot is left alone, and a change made to a paused entitlement by someone else (an extension, say)
    /// is added to its saved remaining validity. Does not call SaveChanges.
    /// </summary>
    public async Task<int> PauseAsync(AccountFreezeRecord record, CancellationToken ct)
    {
        if (record.Status != FreezeStatus.Active)
        {
            return 0;
        }

        var now = clock.GetUtcNow();
        record.StartedAt ??= now;
        var items = ReadSnapshot(record.PausedEntitlementsJson);
        var firstPause = items.Count == 0;
        var bag = await LoadBagAsync(record.UserId, ct);
        var targets = BuildTargets(bag, now);
        var changed = AbsorbExternalChanges(items, targets);
        var closePending = new List<string>();
        var newlyPaused = PauseNew(record, targets, items, now, closePending);
        changed += newlyPaused;
        if (changed == 0)
        {
            return 0;
        }

        RecomputeAccountExpiry(bag);
        record.PausedEntitlementsJson = JsonSupport.Serialize(items);
        record.UpdatedAt = now;
        await ClosePendingSubscriptionFreezeRowsAsync(closePending, now, ct);

        if (newlyPaused > 0)
        {
            var byLearner = record.IsSelfService;
            AddAudit(
                byLearner ? record.UserId : record.RequestedByAdminId ?? "admin",
                byLearner ? "Candidate" : record.RequestedByAdminName ?? "Administrator",
                firstPause ? "Subscriptions frozen" : "Access added during a freeze was paused",
                record,
                JsonSupport.Serialize(new
                {
                    freezeId = record.Id,
                    startedAt = record.StartedAt,
                    scheduledAutoResumeAt = ResolveAutoResumeAt(record, record.StartedAt ?? now),
                    paused = items
                        .Where(i => i.State == PausedEntitlementStates.Paused)
                        .Select(i => new { i.Kind, i.Label, i.RemainingSeconds, i.PreviousExpiresAt, i.AddedDuringFreeze })
                        .ToList()
                }),
                now);
        }

        return changed;
    }

    /// <summary>
    /// Pauses what a running freeze has not paused yet (a purchase, an add-on or an administrator grant made while frozen)
    /// and saves. Safe to call after every fulfilment and from the periodic sweep; does nothing without a running freeze.
    /// </summary>
    public async Task<int> ReconcileActiveFreezeAsync(string userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return 0;
        }

        var hasRunningFreeze = await db.AccountFreezeRecords.AsNoTracking()
            .AnyAsync(r => r.UserId == userId && r.IsCurrent && r.Status == FreezeStatus.Active, ct);
        if (!hasRunningFreeze)
        {
            return 0;
        }

        // The fulfilment that just ran may still hold unsaved rows (a new add-on item, a credit lot): flush them so they are visible.
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }

        var record = await db.AccountFreezeRecords
            .FirstOrDefaultAsync(r => r.UserId == userId && r.IsCurrent && r.Status == FreezeStatus.Active, ct);
        if (record is null)
        {
            return 0;
        }

        var changed = await PauseAsync(record, ct);
        if (changed > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return changed;
    }

    /// <summary>
    /// Ends a freeze: restores every paused entitlement to "now + its saved remaining validity" and closes the record. A
    /// record that is already finished is left untouched (returns false). Does not call SaveChanges.
    /// </summary>
    public async Task<bool> ResumeAsync(
        AccountFreezeRecord record,
        FreezeResumeKind kind,
        FreezeStatus finalStatus,
        string? adminId,
        string? adminName,
        string? reason,
        CancellationToken ct)
    {
        if (record.Status is FreezeStatus.Completed or FreezeStatus.ForceEnded or FreezeStatus.Cancelled or FreezeStatus.Rejected)
        {
            return false;
        }

        var now = clock.GetUtcNow();
        var wasActive = record.Status == FreezeStatus.Active;
        var restoredCount = 0;
        if (wasActive)
        {
            var items = ReadSnapshot(record.PausedEntitlementsJson);
            if (items.Any(i => i.State == PausedEntitlementStates.Paused))
            {
                var bag = await LoadBagAsync(record.UserId, ct);
                var targets = BuildTargets(bag, now);
                AbsorbExternalChanges(items, targets);
                restoredCount = Restore(items, targets, now);
                RecomputeAccountExpiry(bag);
                record.PausedEntitlementsJson = JsonSupport.Serialize(items);
            }

            record.ActualResumeAt = now;
        }

        record.Status = finalStatus;
        record.IsCurrent = false;
        record.EndedAt = now;
        record.UpdatedAt = now;
        if (kind == FreezeResumeKind.Admin)
        {
            record.EndedByAdminId = adminId;
            record.EndedByAdminName = adminName;
            record.EndReason = string.IsNullOrWhiteSpace(reason) ? "Ended by an administrator" : reason.Trim();
        }
        else
        {
            record.EndReason = kind == FreezeResumeKind.Automatic
                ? "Automatic resume at the end of the freeze period"
                : "Resumed by the candidate";
        }

        var actorId = kind switch
        {
            FreezeResumeKind.Admin => adminId ?? "admin",
            FreezeResumeKind.Learner => record.UserId,
            _ => "system"
        };
        var actorName = kind switch
        {
            FreezeResumeKind.Admin => adminName ?? "Administrator",
            FreezeResumeKind.Learner => "Candidate",
            _ => "Automatic resume"
        };
        var action = kind switch
        {
            FreezeResumeKind.Admin => "Subscriptions resumed by an administrator",
            FreezeResumeKind.Learner => "Subscriptions resumed by the candidate",
            _ => "Subscriptions resumed automatically"
        };
        AddAudit(actorId, actorName, action, record, BuildResumeAuditDetails(record, restoredCount), now);
        return true;
    }

    /// <summary>
    /// Ends the freeze with the given id in one transaction (a row lock on PostgreSQL), saves, and sends the "resumed"
    /// message once. Retries, double clicks and a job racing a click all end up with the same single result.
    /// </summary>
    public async Task<FreezeResumeResult> ResumeByIdAsync(
        string freezeId,
        FreezeResumeKind kind,
        FreezeStatus finalStatus,
        string? adminId,
        string? adminName,
        string? reason,
        CancellationToken ct)
    {
        var ownsTransaction = db.Database.CurrentTransaction is null && !db.Database.IsInMemory();
        await using var tx = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null;

        var record = await LoadRecordForUpdateAsync(freezeId, ct);
        if (record is null)
        {
            return new FreezeResumeResult(false, null);
        }

        var wasActive = record.Status == FreezeStatus.Active;
        var changed = await ResumeAsync(record, kind, finalStatus, adminId, adminName, reason, ct);
        if (!changed)
        {
            return new FreezeResumeResult(false, record);
        }

        await db.SaveChangesAsync(ct);
        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }

        if (wasActive)
        {
            await NotifyResumedAsync(record, kind, ct);
        }

        return new FreezeResumeResult(true, record);
    }

    /// <summary>Everything a freeze would pause for this learner right now (nothing is changed).</summary>
    public async Task<IReadOnlyList<FreezePausePreview>> PreviewAsync(string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var bag = await LoadBagAsync(userId, ct);
        var preview = new List<FreezePausePreview>();
        foreach (var target in BuildTargets(bag, now).Where(t => t.Eligible))
        {
            var expiry = target.GetExpiry();
            var start = target.GetStart?.Invoke();
            var validityStart = start is { } startsAt && startsAt > now ? startsAt : now;
            var remaining = expiry is { } endsAt ? Math.Max(0, (endsAt - validityStart).Ticks) : 0;
            preview.Add(new FreezePausePreview(
                target.Kind,
                target.EntityId,
                target.Label,
                target.Internal,
                target.Status,
                target.PlanCode,
                expiry is null,
                expiry,
                remaining));
        }

        return preview;
    }

    // ── Messages ─────────────────────────────────────────────────────────────────────────────

    public async Task NotifyStartedAsync(AccountFreezeRecord record, CancellationToken ct)
    {
        if (notifications is null)
        {
            return;
        }

        var timeZone = await ResolveTimeZoneAsync(record.UserId, ct);
        var resumeAt = ResolveAutoResumeAt(record, record.StartedAt ?? clock.GetUtcNow());
        var message = "Your subscriptions are now frozen. Your remaining time is saved. "
            + $"They resume automatically on {FormatDate(resumeAt, timeZone)} unless you resume them sooner in Settings > My Subscriptions & Packages.";
        await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerFreezeStarted,
            record.UserId,
            nameof(AccountFreezeRecord),
            record.Id,
            "started",
            new Dictionary<string, object?>
            {
                ["freezeId"] = record.Id,
                ["message"] = message,
                ["autoResumeAt"] = resumeAt.ToString("O", CultureInfo.InvariantCulture)
            },
            ct);
    }

    public async Task NotifyResumedAsync(AccountFreezeRecord record, FreezeResumeKind kind, CancellationToken ct)
    {
        if (notifications is null)
        {
            return;
        }

        var timeZone = await ResolveTimeZoneAsync(record.UserId, ct);
        var restored = ReadSnapshot(record.PausedEntitlementsJson)
            .Where(i => i.State == PausedEntitlementStates.Restored
                && !i.Internal
                && i.Kind == PausedEntitlementKinds.Subscription
                && i.RestoredExpiresAt is not null)
            .Take(3)
            .Select(i => $"{i.Label} now runs until {FormatDate(i.RestoredExpiresAt!.Value, timeZone)}.")
            .ToList();

        var lead = kind switch
        {
            FreezeResumeKind.Automatic => "Your subscription has resumed automatically because your freeze period ended.",
            FreezeResumeKind.Admin => "Your subscription has resumed. Our team ended your freeze.",
            _ => "Your subscription has resumed."
        };
        var message = lead + " Your remaining time was saved, so each package and credit has exactly the time it had when you froze it."
            + (restored.Count > 0 ? " " + string.Join(" ", restored) : string.Empty);

        await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerFreezeEnded,
            record.UserId,
            nameof(AccountFreezeRecord),
            record.Id,
            "resumed",
            new Dictionary<string, object?>
            {
                ["freezeId"] = record.Id,
                ["message"] = message,
                ["resumeKind"] = kind.ToString().ToLowerInvariant()
            },
            ct);
    }

    // ── Loading ──────────────────────────────────────────────────────────────────────────────

    private sealed class Bag
    {
        public List<Subscription> Subscriptions { get; set; } = new();
        public List<SubscriptionItem> Items { get; set; } = new();
        public AiPackageCreditAccount? Account { get; set; }
        public List<AiPackageCreditLot> Lots { get; set; } = new();
        public List<AiCreditLedgerEntry> Ledger { get; set; } = new();
        public List<CompanionUserAccess> Companion { get; set; } = new();
        public LearnerUser? Learner { get; set; }
        public Dictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<Bag> LoadBagAsync(string userId, CancellationToken ct)
    {
        var bag = new Bag
        {
            Subscriptions = await db.Subscriptions.Where(s => s.UserId == userId).ToListAsync(ct)
        };

        var subscriptionIds = bag.Subscriptions.Select(s => s.Id).ToList();
        if (subscriptionIds.Count > 0)
        {
            bag.Items = await db.SubscriptionItems.Where(i => subscriptionIds.Contains(i.SubscriptionId)).ToListAsync(ct);
        }

        bag.Account = await db.AiPackageCreditAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
        bag.Lots = await db.AiPackageCreditLots.Where(l => l.UserId == userId).ToListAsync(ct);
        bag.Ledger = await db.AiCreditLedger
            .Where(e => e.UserId == userId && e.TokensDelta > 0 && e.ExpiredByEntryId == null && e.ExpiresAt != null)
            .ToListAsync(ct);
        bag.Companion = await db.CompanionUserAccesses.Where(c => c.UserId == userId).ToListAsync(ct);
        bag.Learner = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var subscription in bag.Subscriptions)
        {
            if (!string.IsNullOrWhiteSpace(subscription.PlanId)) codes.Add(subscription.PlanId);
        }

        foreach (var item in bag.Items)
        {
            if (!string.IsNullOrWhiteSpace(item.ItemCode)) codes.Add(item.ItemCode);
        }

        foreach (var lot in bag.Lots)
        {
            if (!string.IsNullOrWhiteSpace(lot.PackageId)) codes.Add(lot.PackageId);
        }

        if (codes.Count > 0)
        {
            var codeList = codes.ToList();
            var plans = await db.BillingPlans.AsNoTracking()
                .Where(p => codeList.Contains(p.Code) || codeList.Contains(p.Id))
                .Select(p => new { p.Id, p.Code, p.Name })
                .ToListAsync(ct);
            foreach (var plan in plans)
            {
                if (!string.IsNullOrWhiteSpace(plan.Name))
                {
                    bag.Names[plan.Code] = plan.Name;
                    bag.Names.TryAdd(plan.Id, plan.Name);
                }
            }

            var addOns = await db.BillingAddOns.AsNoTracking()
                .Where(a => codeList.Contains(a.Code))
                .Select(a => new { a.Code, a.Name })
                .ToListAsync(ct);
            foreach (var addOn in addOns)
            {
                if (!string.IsNullOrWhiteSpace(addOn.Name))
                {
                    bag.Names.TryAdd(addOn.Code, addOn.Name);
                }
            }
        }

        return bag;
    }

    private async Task<AccountFreezeRecord?> LoadRecordForUpdateAsync(string freezeId, CancellationToken ct)
    {
        if (db.Database.IsNpgsql() && db.Database.CurrentTransaction is not null)
        {
            var locked = await db.AccountFreezeRecords
                .FromSqlInterpolated($"SELECT * FROM \"AccountFreezeRecords\" WHERE \"Id\" = {freezeId} FOR UPDATE")
                .ToListAsync(ct);
            return locked.FirstOrDefault();
        }

        return await db.AccountFreezeRecords.FirstOrDefaultAsync(r => r.Id == freezeId, ct);
    }

    // ── Targets: the clocks a freeze can pause ───────────────────────────────────────────────

    private sealed class PauseTarget
    {
        public string Kind { get; init; } = string.Empty;
        public string EntityId { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public bool Internal { get; init; }
        public bool Eligible { get; init; }
        public DateTimeOffset? CreatedAt { get; init; }
        public DateTimeOffset? MinMoment { get; init; }
        public SubscriptionStatus? Status { get; init; }
        public string? PlanCode { get; init; }
        public Func<DateTimeOffset?> GetExpiry { get; init; } = static () => null;
        public Action<DateTimeOffset?> SetExpiry { get; init; } = static _ => { };
        public Func<DateTimeOffset?>? GetStart { get; init; }
        public Action<DateTimeOffset?>? SetStart { get; init; }
        public Func<string?>? CaptureStatus { get; init; }
        public Func<bool>? StillPaused { get; init; }
        public Action<PausedEntitlement>? OnPaused { get; init; }
        public Action<PausedEntitlement>? OnRestored { get; init; }
        public string Key => PauseKey(Kind, EntityId);
    }

    private static string PauseKey(string kind, string entityId) => kind + "|" + entityId;

    private static List<PauseTarget> BuildTargets(Bag bag, DateTimeOffset now)
    {
        var targets = new List<PauseTarget>();

        foreach (var subscription in bag.Subscriptions)
        {
            var sub = subscription;
            var container = string.Equals(sub.PlanId, Subscription.StandaloneAddonPlanId, StringComparison.OrdinalIgnoreCase);
            var statusOk = sub.Status is SubscriptionStatus.Active or SubscriptionStatus.Trial or SubscriptionStatus.FreezeRequested;
            var live = statusOk && sub.StartedAt <= now && (sub.ExpiresAt is null || sub.ExpiresAt > now);
            targets.Add(new PauseTarget
            {
                Kind = PausedEntitlementKinds.Subscription,
                EntityId = sub.Id,
                Label = container
                    ? "Add-on access"
                    : bag.Names.TryGetValue(sub.PlanId ?? string.Empty, out var planName) ? planName : sub.PlanId ?? "Course package",
                // The hidden add-on container is not a product: only its expiry clock is paused, never its status.
                Eligible = live && (!container || sub.ExpiresAt is not null),
                CreatedAt = null,
                MinMoment = sub.ChangedAt > sub.StartedAt ? sub.ChangedAt : sub.StartedAt,
                Status = sub.Status,
                PlanCode = sub.PlanId,
                GetExpiry = () => sub.ExpiresAt,
                SetExpiry = value => sub.ExpiresAt = value,
                CaptureStatus = () => sub.Status.ToString(),
                StillPaused = container ? null : () => sub.Status == SubscriptionStatus.Frozen,
                OnPaused = container
                    ? null
                    : item =>
                    {
                        // Direct assignment on purpose: Trial -> Frozen is not in the state-machine table, and ChangedAt
                        // is left alone so the choice of the learner's primary package does not move.
                        sub.Status = SubscriptionStatus.Frozen;
                        sub.FrozenSince = item.PausedAt;
                        sub.PendingFreezeRequestDate = null;
                        sub.PreservedRemainingDays = item.Unlimited
                            ? null
                            : (int)Math.Ceiling(TimeSpan.FromTicks(item.RemainingTicks).TotalDays);
                    },
                OnRestored = container
                    ? null
                    : item =>
                    {
                        sub.Status = Enum.TryParse<SubscriptionStatus>(item.PreviousStatus, out var previous)
                            && (previous is SubscriptionStatus.Active or SubscriptionStatus.Trial)
                                ? previous
                                : SubscriptionStatus.Active;
                        sub.FrozenSince = null;
                        sub.PreservedRemainingDays = null;
                    }
            });
        }

        foreach (var addOnItem in bag.Items)
        {
            var item = addOnItem;
            targets.Add(new PauseTarget
            {
                Kind = PausedEntitlementKinds.SubscriptionItem,
                EntityId = item.Id,
                Label = bag.Names.TryGetValue(item.ItemCode, out var addOnName) ? addOnName : item.ItemCode,
                Eligible = item.Status == SubscriptionItemStatus.Active && item.EndsAt is { } endsAt && endsAt > now,
                CreatedAt = item.CreatedAt,
                GetExpiry = () => item.EndsAt,
                SetExpiry = value => item.EndsAt = value,
                GetStart = () => item.StartsAt,
                SetStart = value => { if (value is { } start) item.StartsAt = start; }
            });
        }

        foreach (var creditLot in bag.Lots)
        {
            var lot = creditLot;
            targets.Add(new PauseTarget
            {
                Kind = PausedEntitlementKinds.CreditLot,
                EntityId = lot.Id,
                Label = LotLabel(bag, lot),
                Eligible = !lot.Expired && lot.ExpiresAt is { } lotEnds && lotEnds > now,
                CreatedAt = lot.CreatedAt,
                GetExpiry = () => lot.ExpiresAt,
                SetExpiry = value => lot.ExpiresAt = value,
                GetStart = () => lot.ValidFrom,
                SetStart = value => lot.ValidFrom = value
            });
        }

        // A learner with no lots keeps the balance on the account itself; with lots, the account expiry is derived from them.
        if (bag.Account is { } account && bag.Lots.Count == 0)
        {
            targets.Add(new PauseTarget
            {
                Kind = PausedEntitlementKinds.CreditAccount,
                EntityId = account.Id,
                Label = "Practice credits",
                Eligible = !account.ExpiredBecausePassed && account.ExpiresAt is { } accountEnds && accountEnds > now,
                CreatedAt = account.CreatedAt,
                GetExpiry = () => account.ExpiresAt,
                SetExpiry = value => account.ExpiresAt = value
            });
        }

        foreach (var ledgerEntry in bag.Ledger)
        {
            var entry = ledgerEntry;
            targets.Add(new PauseTarget
            {
                Kind = PausedEntitlementKinds.CreditLedger,
                EntityId = entry.Id,
                Label = string.IsNullOrWhiteSpace(entry.Description) ? "Credits" : entry.Description!,
                Eligible = entry.TokensDelta > 0 && entry.ExpiredByEntryId == null && entry.ExpiresAt is { } entryEnds && entryEnds > now,
                CreatedAt = entry.CreatedAt,
                GetExpiry = () => entry.ExpiresAt,
                SetExpiry = value => entry.ExpiresAt = value
            });
        }

        foreach (var companionAccess in bag.Companion)
        {
            var access = companionAccess;
            targets.Add(new PauseTarget
            {
                Kind = PausedEntitlementKinds.CompanionAccess,
                EntityId = access.Id,
                Label = "Sami learning companion access",
                Eligible = access.Enabled && access.ExpiresAt is { } accessEnds && accessEnds > now,
                CreatedAt = access.CreatedAt,
                GetExpiry = () => access.ExpiresAt,
                SetExpiry = value => access.ExpiresAt = value
            });
        }

        if (bag.Learner is { } learner)
        {
            // The sign-in gate: if this passed during a long freeze the candidate could not even sign in to resume.
            targets.Add(new PauseTarget
            {
                Kind = PausedEntitlementKinds.LoginAccess,
                EntityId = learner.Id,
                Label = "Account access period",
                Internal = true,
                Eligible = learner.AccessExpiresAt is { } loginEnds && loginEnds > now,
                GetExpiry = () => learner.AccessExpiresAt,
                SetExpiry = value => learner.AccessExpiresAt = value
            });
        }

        return targets;
    }

    private static string LotLabel(Bag bag, AiPackageCreditLot lot)
    {
        if (!string.IsNullOrWhiteSpace(lot.PackageId) && bag.Names.TryGetValue(lot.PackageId, out var name))
        {
            return name + " credits";
        }

        return string.Equals(lot.PackageId, "admin", StringComparison.OrdinalIgnoreCase)
            ? "Credits added by our team"
            : "Practice credits";
    }

    // ── Pause / absorb / restore ─────────────────────────────────────────────────────────────

    private int PauseNew(
        AccountFreezeRecord record,
        List<PauseTarget> targets,
        List<PausedEntitlement> items,
        DateTimeOffset now,
        List<string> closePendingFor)
    {
        var startedAt = record.StartedAt ?? now;
        var ceiling = ResolveAutoResumeAt(record, startedAt);
        var changed = 0;

        foreach (var target in targets)
        {
            if (!target.Eligible)
            {
                continue;
            }

            var existing = items.FirstOrDefault(i =>
                i.State == PausedEntitlementStates.Paused && i.Kind == target.Kind && i.EntityId == target.EntityId);
            if (existing is not null)
            {
                if (target.StillPaused is null || target.StillPaused())
                {
                    continue;
                }

                // The row was re-activated while frozen (a new plan reused it): its old pause no longer applies; pause it afresh.
                existing.State = PausedEntitlementStates.Superseded;
                existing.SkipReason = "reactivated_during_freeze";
            }

            // Something that came into being (or was changed, for a package that has no creation time) after the freeze
            // started is paused from that instant: its validity starts at the resume, not at the freeze start.
            var createdSince = target.CreatedAt is { } created && created > startedAt;
            var changedSince = target.CreatedAt is null && target.MinMoment is { } lastChange && lastChange > startedAt;
            var addedDuring = existing is not null || createdSince || changedSince;
            var moment = startedAt;
            if (addedDuring)
            {
                var basis = target.CreatedAt ?? target.MinMoment;
                moment = basis is { } basisAt && basisAt > startedAt ? basisAt : now;
            }

            if (moment > now)
            {
                moment = now;
            }

            var expiry = target.GetExpiry();
            var start = target.GetStart?.Invoke();
            long offsetTicks = 0;
            if (start is { } startsAt && startsAt > moment)
            {
                offsetTicks = (startsAt - moment).Ticks;
            }

            long remainingTicks = 0;
            if (expiry is { } expiresAt)
            {
                var validityStart = moment + TimeSpan.FromTicks(offsetTicks);
                remainingTicks = Math.Max(0, (expiresAt - validityStart).Ticks);
            }

            var entry = new PausedEntitlement
            {
                Kind = target.Kind,
                EntityId = target.EntityId,
                Label = target.Label,
                Internal = target.Internal,
                PreviousStatus = target.CaptureStatus?.Invoke(),
                Unlimited = expiry is null,
                PreviousExpiresAt = expiry,
                RemainingTicks = remainingTicks,
                RemainingSeconds = remainingTicks / TimeSpan.TicksPerSecond,
                StartOffsetTicks = offsetTicks,
                PausedAt = moment,
                AddedDuringFreeze = addedDuring,
                State = PausedEntitlementStates.Paused
            };

            if (expiry is not null)
            {
                entry.PausedExpiresAt = ceiling + TimeSpan.FromTicks(offsetTicks) + TimeSpan.FromTicks(remainingTicks);
                target.SetExpiry(entry.PausedExpiresAt);
            }

            if (offsetTicks > 0 && target.SetStart is not null)
            {
                entry.PausedStartsAt = ceiling + TimeSpan.FromTicks(offsetTicks);
                target.SetStart(entry.PausedStartsAt);
            }

            if (target.Kind == PausedEntitlementKinds.Subscription
                && string.Equals(entry.PreviousStatus, nameof(SubscriptionStatus.FreezeRequested), StringComparison.Ordinal))
            {
                closePendingFor.Add(target.EntityId);
            }

            target.OnPaused?.Invoke(entry);
            items.Add(entry);
            changed++;
        }

        return changed;
    }

    /// <summary>
    /// A paused entitlement whose expiry was changed by someone else while frozen (an access extension, say) keeps the
    /// change: the difference is added to its saved remaining validity and the parked value follows.
    /// </summary>
    private static int AbsorbExternalChanges(List<PausedEntitlement> items, List<PauseTarget> targets)
    {
        var lookup = targets.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var changed = 0;
        foreach (var item in items.Where(i => i.State == PausedEntitlementStates.Paused))
        {
            if (!lookup.TryGetValue(PauseKey(item.Kind, item.EntityId), out var target)
                || item.PausedExpiresAt is not { } parked
                || (target.StillPaused is not null && !target.StillPaused()))
            {
                continue;
            }

            var observed = target.GetExpiry();
            if (observed is null)
            {
                item.Unlimited = true;
                item.PausedExpiresAt = null;
                item.RemainingTicks = 0;
                item.RemainingSeconds = 0;
                changed++;
                continue;
            }

            var delta = observed.Value - parked;
            if (Math.Abs(delta.TotalSeconds) < ToleranceSeconds)
            {
                continue;
            }

            item.RemainingTicks = Math.Max(0, item.RemainingTicks + delta.Ticks);
            item.RemainingSeconds = item.RemainingTicks / TimeSpan.TicksPerSecond;
            item.PausedExpiresAt = observed;
            changed++;
        }

        return changed;
    }

    private static int Restore(List<PausedEntitlement> items, List<PauseTarget> targets, DateTimeOffset now)
    {
        var lookup = targets.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var restored = 0;
        foreach (var item in items.Where(i => i.State == PausedEntitlementStates.Paused))
        {
            if (!lookup.TryGetValue(PauseKey(item.Kind, item.EntityId), out var target))
            {
                item.State = PausedEntitlementStates.Skipped;
                item.SkipReason = "removed_during_freeze";
                continue;
            }

            if (target.StillPaused is not null && !target.StillPaused())
            {
                item.State = PausedEntitlementStates.Skipped;
                item.SkipReason = "changed_during_freeze";
                continue;
            }

            var offset = TimeSpan.FromTicks(item.StartOffsetTicks);
            if (!item.Unlimited)
            {
                var expiry = now + offset + TimeSpan.FromTicks(item.RemainingTicks);
                target.SetExpiry(expiry);
                item.RestoredExpiresAt = expiry;
            }

            if (item.StartOffsetTicks > 0 && target.SetStart is not null)
            {
                target.SetStart(now + offset);
            }

            target.OnRestored?.Invoke(item);
            item.State = PausedEntitlementStates.Restored;
            item.RestoredAt = now;
            restored++;
        }

        return restored;
    }

    /// <summary>The account-level expiry is the latest expiry of its live lots (as the credit service derives it).</summary>
    private static void RecomputeAccountExpiry(Bag bag)
    {
        if (bag.Account is null || bag.Lots.Count == 0)
        {
            return;
        }

        var expiries = bag.Lots
            .Where(l => !l.Expired && l.ExpiresAt != null)
            .Select(l => l.ExpiresAt!.Value)
            .ToList();
        if (expiries.Count > 0)
        {
            bag.Account.ExpiresAt = expiries.Max();
        }
    }

    private async Task ClosePendingSubscriptionFreezeRowsAsync(List<string> subscriptionIds, DateTimeOffset now, CancellationToken ct)
    {
        if (subscriptionIds.Count == 0)
        {
            return;
        }

        var rows = await db.SubscriptionFreezes
            .Where(f => subscriptionIds.Contains(f.SubscriptionId) && f.RequestStatus == "pending")
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            row.RequestStatus = "completed";
            row.FreezeEndDate = now;
            row.AdminNotes = "Superseded by the account freeze.";
            row.UpdatedAt = now;
        }
    }

    // ── Audit and wording ────────────────────────────────────────────────────────────────────

    private void AddAudit(string actorId, string actorName, string action, AccountFreezeRecord record, string details, DateTimeOffset now)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = Truncate(actorId, 64),
            ActorName = Truncate(actorName, 128),
            Action = Truncate(action, 128),
            ResourceType = nameof(AccountFreezeRecord),
            ResourceId = record.Id,
            Details = details
        });
    }

    private static string BuildResumeAuditDetails(AccountFreezeRecord record, int restoredCount)
    {
        var items = ReadSnapshot(record.PausedEntitlementsJson)
            .Select(i => new
            {
                i.Kind,
                i.Label,
                i.State,
                i.RemainingSeconds,
                i.PreviousExpiresAt,
                i.RestoredExpiresAt,
                i.SkipReason
            })
            .ToList();
        return JsonSupport.Serialize(new
        {
            freezeId = record.Id,
            startedAt = record.StartedAt,
            scheduledAutoResumeAt = record.AutoResumeAt ?? record.EndedAt,
            actualResumeAt = record.ActualResumeAt,
            restoredCount,
            entitlements = items
        });
    }

    private async Task<string?> ResolveTimeZoneAsync(string userId, CancellationToken ct)
        => await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Timezone)
            .FirstOrDefaultAsync(ct);

    private static string FormatDate(DateTimeOffset value, string? timeZoneId)
    {
        try
        {
            var zone = string.IsNullOrWhiteSpace(timeZoneId) ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return TimeZoneInfo.ConvertTime(value, zone).ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return value.UtcDateTime.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        }
    }

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..max];
}

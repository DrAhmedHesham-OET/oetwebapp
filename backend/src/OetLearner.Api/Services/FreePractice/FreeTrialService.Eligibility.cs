using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>Email rules of the trial: one canonical mailbox per person, and no temporary addresses.</summary>
public static class FreeTrialEmail
{
    /// <summary>Lower case; a <c>+tag</c> removed for every provider; dots removed for Gmail (googlemail.com reads as gmail.com).</summary>
    public static string Canonical(string? email)
    {
        var value = (email ?? string.Empty).Trim().ToLowerInvariant();
        var at = value.LastIndexOf('@');
        if (at <= 0 || at == value.Length - 1) return value;
        var local = value[..at];
        var domain = value[(at + 1)..];
        var plus = local.IndexOf('+');
        if (plus > 0) local = local[..plus];
        if (domain is "gmail.com" or "googlemail.com")
        {
            domain = "gmail.com";
            local = local.Replace(".", string.Empty, StringComparison.Ordinal);
        }
        return $"{local}@{domain}";
    }

    /// <summary>Well-known temporary email services. Admins add more with <c>free_trial.disposable_domains_extra</c>.</summary>
    private static readonly HashSet<string> BuiltIn = new(StringComparer.OrdinalIgnoreCase)
    {
        "10minutemail.com", "10minutemail.net", "20minutemail.com", "33mail.com", "anonaddy.me", "burnermail.io", "byom.de",
        "dispostable.com", "dropmail.me", "emailondeck.com", "fakeinbox.com", "fakemail.net", "getairmail.com", "getnada.com",
        "guerrillamail.biz", "guerrillamail.com", "guerrillamail.de", "guerrillamail.info", "guerrillamail.net", "guerrillamail.org",
        "guerrillamailblock.com", "harakirimail.com", "inboxbear.com", "inboxkitten.com", "incognitomail.org", "jetable.org",
        "mail.tm", "mail-temp.com", "mailcatch.com", "maildrop.cc", "mailinator.com", "mailinator.net", "mailnesia.com",
        "mailpoof.com", "mintemail.com", "moakt.com", "mohmal.com", "mytemp.email", "nada.email", "sharklasers.com",
        "spam4.me", "spambox.us", "spamgourmet.com", "tempail.com", "tempinbox.com", "tempmail.com", "tempmail.net",
        "tempmail.plus", "tempmailo.com", "temp-mail.io", "temp-mail.org", "tempr.email", "throwawaymail.com", "tmail.ws",
        "tmpmail.net", "tmpmail.org", "trashmail.com", "trashmail.de", "trashmail.net", "yopmail.com", "yopmail.fr",
        "yopmail.net", "emailfake.com", "fakemailgenerator.com", "minuteinbox.com", "luxusmail.org", "1secmail.com",
        "1secmail.net", "1secmail.org", "grr.la", "pokemail.net", "spamex.com", "mailforspam.com", "temporarymail.com",
    };

    public static bool IsDisposable(string? email)
    {
        var value = (email ?? string.Empty).Trim();
        var at = value.LastIndexOf('@');
        if (at < 0) return false;
        var domain = value[(at + 1)..].ToLowerInvariant();
        if (BuiltIn.Contains(domain)) return true;
        foreach (var extra in Tunables.FreeTrialDisposableDomainsExtra.Value)
        {
            var d = extra.Trim().TrimStart('@').ToLowerInvariant();
            if (d.Length > 0 && (domain == d || domain.EndsWith("." + d, StringComparison.Ordinal))) return true;
        }
        return false;
    }
}

public sealed partial class FreeTrialService
{
    /// <summary>
    /// The learner's trial wallet, created once. Returns the stored row, or a transient refusal that is NOT stored (unverified email, a
    /// temporary address, a VPN or proxy): fixing it lets the learner claim later. A stored decision (granted, under review, denied,
    /// redeemed, not offered) never changes by itself, and the allocation ledger row has a unique key, so there is never a second allocation.
    /// </summary>
    internal async Task<(FreeTrialAccount? Account, ApiException? Transient)> EnsureAccountAsync(
        LearnerDbContext db, string userId, FreeTrialSignals signals, bool recordEvents, CancellationToken ct)
    {
        var existing = await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (existing is not null) return (existing, null);

        var now = clock.GetUtcNow();
        if (!FreeTrialMode.IsOneTime(now)) return (null, null);

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Role, u.Email, u.AuthAccountId })
            .FirstOrDefaultAsync(ct);
        if (user is null || !string.Equals(user.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal)) return (null, null);

        var auth = user.AuthAccountId is null
            ? null
            : await db.ApplicationUserAccounts.AsNoTracking()
                .Where(a => a.Id == user.AuthAccountId)
                .Select(a => new { a.Email, a.EmailVerifiedAt })
                .FirstOrDefaultAsync(ct);
        var email = auth?.Email ?? user.Email;
        var ipHash = HashIdentifier(signals.IpAddress);
        var deviceHash = HashIdentifier(signals.DeviceId);

        ApiException? transient = null;
        string? transientKind = null;
        if (Tunables.FreeTrialRequireVerifiedEmail.Value && auth?.EmailVerifiedAt is null)
        {
            transient = FreeTrialMessages.Create(FreeTrialMessages.EmailUnverified);
            transientKind = "blocked_unverified";
        }
        else if (Tunables.FreeTrialBlockDisposableEmail.Value && FreeTrialEmail.IsDisposable(email))
        {
            transient = FreeTrialMessages.Create(FreeTrialMessages.DisposableEmail);
            transientKind = "blocked_disposable";
        }
        else if (await VpnRefusalAsync(db, userId, recordEvents, ct) is { } vpn)
        {
            transient = vpn;
        }

        if (transient is not null)
        {
            if (recordEvents)
            {
                if (transientKind is not null) AddEvent(db, userId, transientKind, null, ipHash, deviceHash, now);
                await db.SaveChangesAsync(ct);
            }
            return (null, transient);
        }

        await using var transaction = await BeginLockedAsync(db, userId, ct);
        var raced = await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (raced is not null) return (raced, null);

        var emailHash = HashIdentifier(FreeTrialEmail.Canonical(email));
        var printHash = HashIdentifier(signals.Fingerprint);
        var reasons = new List<string>();
        var evidence = new Dictionary<string, object?>();
        string status;

        if (await HasPaidHistoryAsync(db, userId, now, ct))
        {
            status = FreeTrialStatuses.NotOffered;
            reasons.Add("paid_access");
        }
        else if (await HasUsedWeeklyFreePracticeAsync(db, userId, ct))
        {
            status = FreeTrialStatuses.Redeemed;
            reasons.Add("free_practice_used");
        }
        else
        {
            status = FreeTrialStatuses.Granted;

            // Strong links: the same mailbox, or an account an administrator linked, that already had the trial, free practice or paid access.
            List<string> sameMailbox = emailHash is null
                ? []
                : await db.FreeTrialAccounts.AsNoTracking()
                    .Where(a => a.EmailHash == emailHash && a.UserId != userId)
                    .Select(a => a.UserId).Take(10).ToListAsync(ct);
            if (sameMailbox.Count > 0)
            {
                status = FreeTrialStatuses.Denied;
                reasons.Add("same_mailbox");
                evidence["sameMailboxAccounts"] = sameMailbox;
            }

            var linked = await LinkedUserIdsAsync(db, userId, ct);
            var linkedWithHistory = new List<string>();
            foreach (var other in linked)
            {
                if (await db.FreeTrialAccounts.AnyAsync(a => a.UserId == other, ct)
                    || await HasUsedWeeklyFreePracticeAsync(db, other, ct)
                    || await HasPaidHistoryAsync(db, other, now, ct))
                {
                    linkedWithHistory.Add(other);
                }
            }
            if (linkedWithHistory.Count > 0)
            {
                status = FreeTrialStatuses.Denied;
                reasons.Add("linked_account");
                evidence["linkedAccounts"] = linkedWithHistory;
            }

            if (status == FreeTrialStatuses.Granted)
            {
                // Soft signals never refuse on their own: a shared network, device or browser is held for an administrator.
                if (ipHash is not null)
                {
                    var since = now.AddDays(-Tunables.FreeTrialIpWindowDays.Value);
                    var sameNetwork = (await db.FreeTrialAccounts.AsNoTracking()
                            .Where(a => a.IpHash == ipHash && a.UserId != userId
                                && (a.Status == FreeTrialStatuses.Granted || a.Status == FreeTrialStatuses.PendingReview))
                            .Select(a => new { a.UserId, a.CreatedAt })
                            .Take(200)
                            .ToListAsync(ct))
                        .Where(a => a.CreatedAt >= since)
                        .Select(a => a.UserId)
                        .ToList();
                    evidence["sameNetworkTrials"] = sameNetwork.Count;
                    if (sameNetwork.Count >= Tunables.FreeTrialIpRegistrationsBeforeReview.Value)
                    {
                        reasons.Add("shared_network");
                        evidence["sameNetworkAccounts"] = sameNetwork.Take(20).ToList();
                    }
                }

                if (Tunables.FreeTrialDeviceReview.Value)
                {
                    var sharedDevice = new HashSet<string>(StringComparer.Ordinal);
                    if (deviceHash is not null)
                    {
                        sharedDevice.UnionWith(await db.FreeTrialAccounts.AsNoTracking()
                            .Where(a => a.DeviceHash == deviceHash && a.UserId != userId)
                            .Select(a => a.UserId).Take(20).ToListAsync(ct));

                        // The same app install signed in to another account that already used the trial or free practice.
                        var authIds = await db.RefreshTokenRecords.AsNoTracking()
                            .Where(t => t.DeviceId == signals.DeviceId && t.ApplicationUserAccountId != user.AuthAccountId)
                            .Select(t => t.ApplicationUserAccountId).Distinct().Take(20).ToListAsync(ct);
                        if (authIds.Count > 0)
                        {
                            var learners = await db.Users.AsNoTracking()
                                .Where(u => u.AuthAccountId != null && authIds.Contains(u.AuthAccountId))
                                .Select(u => u.Id).Take(20).ToListAsync(ct);
                            foreach (var other in learners)
                            {
                                if (await db.FreeTrialAccounts.AnyAsync(a => a.UserId == other && a.Allocated > 0, ct)
                                    || await HasUsedWeeklyFreePracticeAsync(db, other, ct))
                                {
                                    sharedDevice.Add(other);
                                }
                            }
                        }
                    }
                    if (sharedDevice.Count > 0)
                    {
                        reasons.Add("shared_device");
                        evidence["sharedDeviceAccounts"] = sharedDevice.Take(20).ToList();
                    }

                    if (printHash is not null)
                    {
                        var samePrint = await db.FreeTrialAccounts.AsNoTracking()
                            .Where(a => a.FingerprintHash == printHash && a.UserId != userId)
                            .Select(a => a.UserId).Take(20).ToListAsync(ct);
                        if (samePrint.Count > 0)
                        {
                            reasons.Add("shared_browser");
                            evidence["sharedBrowserAccounts"] = samePrint;
                        }
                    }
                }

                if (reasons.Count > 0) status = FreeTrialStatuses.PendingReview;
            }
        }

        var account = new FreeTrialAccount
        {
            Id = NewId("fta"),
            UserId = userId,
            Status = status,
            ReasonCodes = reasons.Count == 0 ? null : Fit(string.Join(",", reasons), 400),
            EmailHash = emailHash,
            DeviceHash = deviceHash,
            FingerprintHash = printHash,
            IpHash = ipHash,
            EvidenceJson = evidence.Count == 0 ? null : JsonSerializer.Serialize(evidence, Json),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.FreeTrialAccounts.Add(account);
        if (status == FreeTrialStatuses.Granted) Allocate(db, account, now, null);
        AddEvent(db, userId, $"claim_{status}", account.ReasonCodes, ipHash, deviceHash, now);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        db.Entry(account).State = EntityState.Detached;
        return (account, null);
    }

    /// <summary>The one allocation of a wallet. Its ledger key is unique per account, so a race or a second approval can never allocate twice.</summary>
    internal static void Allocate(LearnerDbContext db, FreeTrialAccount account, DateTimeOffset now, FreePracticeActor? actor)
    {
        var allocation = Tunables.FreeTrialAllocation.Value;
        account.Status = FreeTrialStatuses.Granted;
        account.Allocated = allocation;
        account.Balance = allocation;
        account.GrantedAt = now;
        account.UpdatedAt = now;
        AddLedger(db, account, FreeTrialLedgerKinds.Allocation, allocation, null, $"allocation:{account.UserId}", "trial_granted", actor, now);
    }

    /// <summary>Current or previous paid access: a paid or admin-allocated package (any status but a trial or an unpaid pending order), live paid training, or a completed payment.</summary>
    internal static async Task<bool> HasPaidHistoryAsync(LearnerDbContext db, string userId, DateTimeOffset now, CancellationToken ct)
        => await db.Subscriptions.AsNoTracking().AnyAsync(s => s.UserId == userId
                && s.Status != SubscriptionStatus.Pending && s.Status != SubscriptionStatus.Trial, ct)
           || await db.PaymentTransactions.AsNoTracking().AnyAsync(p => p.LearnerUserId == userId && p.Status == "completed" && p.Amount > 0, ct)
           || await FreePracticePaidTraining.HasAsync(db, userId, now, ct);

    /// <summary>Any free practice the weekly campaign paid for (an attempt that was given back does not count).</summary>
    internal static Task<bool> HasUsedWeeklyFreePracticeAsync(LearnerDbContext db, string userId, CancellationToken ct)
        => db.FreePracticeUsages.AsNoTracking().AnyAsync(u => u.UserId == userId
            && u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed, ct);

    internal static async Task<List<string>> LinkedUserIdsAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var forward = await db.FreeTrialAccountLinks.AsNoTracking().Where(l => l.UserId == userId).Select(l => l.LinkedUserId).ToListAsync(ct);
        var backward = await db.FreeTrialAccountLinks.AsNoTracking().Where(l => l.LinkedUserId == userId).Select(l => l.UserId).ToListAsync(ct);
        return forward.Concat(backward).Distinct(StringComparer.Ordinal).Take(50).ToList();
    }

    // ── Learner reads ────────────────────────────────────────────────────────────────────────────────────────

    public async Task<FreeTrialStatusResponse> GetStatusAsync(string userId, FreeTrialSignals? signals, bool claim, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        return await BuildStatusAsync(db, userId, signals, claim, ct);
    }

    private async Task<FreeTrialStatusResponse> BuildStatusAsync(
        LearnerDbContext db, string userId, FreeTrialSignals? signals, bool claim, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var live = FreeTrialMode.IsOneTime(now);
        var mode = live ? FreeTrialMode.OneTime : FreeTrialMode.Weekly;
        var promo = FreeTrialMode.LivePromo(now) is { } p ? new FreeTrialPromoView(p.Title, p.Text, p.EndsAt) : null;
        var threshold = Tunables.FreeTrialLowBalanceThreshold.Value;

        FreeTrialStatusResponse Build(string state, FreeTrialAccount? account, FreeTrialActiveAttemptView? active, string? code)
        {
            var balance = account?.Balance ?? 0;
            var (title, message) = code is null ? ((string?)null, (string?)null) : FreeTrialMessages.Text(code, balance);
            return new FreeTrialStatusResponse(
                mode, live, state,
                account is { Allocated: > 0 } ? account.Allocated : Tunables.FreeTrialAllocation.Value,
                balance, account?.Reserved ?? 0, account?.Spent ?? 0,
                FreeTrialMode.Skills.Select(s => new FreeTrialSkillCost(s, FreeTrialMode.Label(s), FreeTrialMode.CostOf(s),
                    state == "granted" && balance >= FreeTrialMode.CostOf(s))).ToList(),
                threshold,
                state == "granted" && balance > 0 && balance <= threshold,
                Tunables.FreeTrialUpgradeUrl.Value,
                Tunables.FreeTrialSupportUrl.Value,
                promo, active, title, message);
        }

        if (!live) return Build("unavailable", null, null, null);

        var role = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Role).FirstOrDefaultAsync(ct);
        if (!string.Equals(role, ApplicationUserRoles.Learner, StringComparison.Ordinal)) return Build("not_learner", null, null, null);

        FreeTrialAccount? account;
        if (claim)
        {
            var (row, transient) = await EnsureAccountAsync(db, userId, signals ?? CurrentSignals(), recordEvents: true, ct);
            if (transient is not null)
            {
                var state = transient.ErrorCode switch
                {
                    FreeTrialMessages.EmailUnverified => "email_unverified",
                    FreeTrialMessages.VpnDetected => "vpn_detected",
                    _ => "disposable_email",
                };
                return Build(state, null, null, transient.ErrorCode);
            }
            account = row;
        }
        else
        {
            account = await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
        }

        if (account is null) return Build("unclaimed", null, null, null);

        switch (account.Status)
        {
            case FreeTrialStatuses.PendingReview: return Build("pending_review", account, null, FreeTrialMessages.UnderReview);
            case FreeTrialStatuses.Denied: return Build("denied", account, null, FreeTrialMessages.Redeemed);
            case FreeTrialStatuses.Redeemed: return Build("redeemed", account, null, FreeTrialMessages.Redeemed);
            case FreeTrialStatuses.NotOffered: return Build("not_offered", account, null, null);
        }

        var open = await OpenReservationsAsync(db, userId, ct);
        var blocking = await FirstBlockingAsync(db, open, null, now, ct);
        var activeView = blocking is null
            ? null
            : new FreeTrialActiveAttemptView(blocking.Skill, blocking.ContentId,
                blocking.ContentId is null ? null : FreeTrialMode.LearnerUrl(blocking.Skill, blocking.ContentId),
                blocking.CreatedAt, blocking.ActiveUntil);

        // Never "exhausted" while credits are held: a held attempt may still be refunded.
        return account.Balance <= 0 && account.Reserved <= 0
            ? Build("exhausted", account, activeView, FreeTrialMessages.Exhausted)
            : Build("granted", account, activeView, null);
    }

    public async Task<FreeTrialCatalogResponse> GetCatalogAsync(string userId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var status = await BuildStatusAsync(db, userId, null, claim: true, ct);
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, ct);
        if (!status.Live) return new FreeTrialCatalogResponse(status, profession, []);

        var rows = await db.FreeTrialContentItems.AsNoTracking()
            .Where(i => i.Active && i.QualityApproved && (i.ProfessionId == "all" || (profession != null && i.ProfessionId == profession)))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Title)
            .ToListAsync(ct);
        rows = await FilterPublishedAsync(db, rows, ct);

        var skills = FreeTrialMode.Skills.Select(skill =>
        {
            var cost = FreeTrialMode.CostOf(skill);
            var items = rows.Where(r => r.Skill == skill)
                .GroupBy(r => r.ContentId).Select(g => g.OrderBy(r => r.ProfessionId == "all" ? 1 : 0).First())
                .Take(FreeTrialMode.CatalogMax(skill))
                .Select(r => new FreeTrialCatalogItem(r.Id, r.ContentId, r.Title, FreeTrialMode.LearnerUrl(skill, r.ContentId), cost,
                    status.State == "granted" && status.Balance >= cost))
                .ToList();
            return new FreeTrialCatalogSkill(skill, FreeTrialMode.Label(skill), cost, items);
        }).ToList();

        return new FreeTrialCatalogResponse(status, profession, skills);
    }

    /// <summary>Drops catalogue rows whose content is no longer published (or no longer candidate-visible), so the Centre never links to a dead page.</summary>
    internal static async Task<List<FreeTrialContentItem>> FilterPublishedAsync(LearnerDbContext db, List<FreeTrialContentItem> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return rows;
        var paperIds = rows.Where(r => r.Skill is FreePracticeSkills.Listening or FreePracticeSkills.Reading).Select(r => r.ContentId).Distinct().ToList();
        var livePapers = paperIds.Count == 0
            ? new HashSet<string>()
            : (await db.ContentPapers.AsNoTracking()
                .Where(p => paperIds.Contains(p.Id) && p.Status == ContentStatus.Published && p.CandidateVisible)
                .Select(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var scenarioIds = rows.Where(r => r.Skill == FreePracticeSkills.Writing)
            .Select(r => Guid.TryParse(r.ContentId, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
        var liveScenarios = scenarioIds.Count == 0
            ? new HashSet<string>()
            : (await db.WritingScenarios.AsNoTracking()
                .Where(s => scenarioIds.Contains(s.Id) && s.Status == "published")
                .Select(s => s.Id).ToListAsync(ct)).Select(g => g.ToString("D")).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var cardIds = rows.Where(r => r.Skill == FreePracticeSkills.Speaking).Select(r => r.ContentId).Distinct().ToList();
        var liveCards = cardIds.Count == 0
            ? new HashSet<string>()
            : (await db.RolePlayCards.AsNoTracking()
                .Where(c => cardIds.Contains(c.Id) && c.Status == ContentStatus.Published)
                .Select(c => c.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        return rows.Where(r => r.Skill switch
        {
            FreePracticeSkills.Listening or FreePracticeSkills.Reading => livePapers.Contains(r.ContentId),
            FreePracticeSkills.Writing => liveScenarios.Contains(r.ContentId),
            FreePracticeSkills.Speaking => liveCards.Contains(r.ContentId),
            _ => false,
        }).ToList();
    }

    public async Task RecordUpgradeClickAsync(string userId, string? source, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            AddEvent(db, userId, "upgrade_click", string.IsNullOrWhiteSpace(source) ? null : Fit(source.Trim(), 60), null, null, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Free trial upgrade click could not be recorded for {UserId}.", userId);
        }
    }
}

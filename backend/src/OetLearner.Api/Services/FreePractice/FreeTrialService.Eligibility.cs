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
    /// <summary>How an account came to be evaluated: the learner's own claim, a single administrator action, or a bulk audience action.</summary>
    internal sealed record EnsureOptions(string Source, FreePracticeActor? Actor, bool CheckVpn, bool RecordEvents, bool Force = false);

    /// <summary>The hashed device identifiers of one request: the server-issued cookie and the app's device id are confirmed devices; the browser fingerprint is evidence only.</summary>
    internal sealed record Devices(string? Server, string? Client, string? Print);

    private sealed record Verdict(string Status, List<string> Reasons, Dictionary<string, object?> Evidence)
    {
        public bool Grant => Status == FreeTrialStatuses.Granted;
    }

    private static readonly string[] CommercialReasons =
        [FreeTrialReasons.PaidActive, FreeTrialReasons.PaidPast, FreeTrialReasons.WeeklyUsed, FreeTrialReasons.WeeklyNeverUsed, FreeTrialReasons.SampleUser];

    internal Devices DevicesOf(FreeTrialSignals signals)
        => new(HashIdentifier(signals.ServerDeviceId), HashIdentifier(signals.DeviceId), HashIdentifier(signals.Fingerprint));

    /// <summary>
    /// The learner's trial wallet, created once. Returns the stored row, or a transient refusal that is NOT stored (unverified email, a
    /// temporary address, a VPN or proxy, no usable content yet): fixing it lets the learner claim later. A granted wallet never changes by
    /// itself and its allocation ledger row has a unique key, so there is never a second allocation. An account the saved policy excluded
    /// (not offered, redeemed, or denied by an override) is re-judged when the policy version changes or after a few minutes, so a package that
    /// expired or an override that was removed takes effect without any manual step.
    /// </summary>
    internal Task<(FreeTrialAccount? Account, ApiException? Transient)> EnsureAccountAsync(
        LearnerDbContext db, string userId, FreeTrialSignals signals, bool recordEvents, CancellationToken ct)
        => EnsureCoreAsync(db, userId, signals, new EnsureOptions(FreeTrialGrantSources.Auto, null, CheckVpn: true, recordEvents), ct);

    internal static bool IsReevaluable(FreeTrialAccount account)
        => account.Allocated == 0
           && (account.Status is FreeTrialStatuses.NotOffered or FreeTrialStatuses.Redeemed
               || (account.Status == FreeTrialStatuses.Denied
                   && (account.ReasonCodes ?? string.Empty).Contains(FreeTrialReasons.OverrideDeny, StringComparison.Ordinal)));

    private async Task<bool> NeedsReevaluationAsync(LearnerDbContext db, FreeTrialAccount account, DateTimeOffset now, bool force, CancellationToken ct)
    {
        if (!IsReevaluable(account)) return false;
        if (force) return true;
        var version = await db.FreeTrialPolicyVersions.AsNoTracking().MaxAsync(v => (int?)v.Version, ct) ?? 0;
        return account.PolicyVersion != version || account.UpdatedAt <= now.AddMinutes(-Tunables.FreeTrialReevaluateMinutes.Value);
    }

    private async Task<(ApiException? Transient, string? Kind)> TransientAsync(
        LearnerDbContext db, string userId, string? email, bool verified, EnsureOptions options, CancellationToken ct)
    {
        if (Tunables.FreeTrialRequireVerifiedEmail.Value && !verified) return (FreeTrialMessages.Create(FreeTrialMessages.EmailUnverified), "blocked_unverified");
        if (Tunables.FreeTrialBlockDisposableEmail.Value && FreeTrialEmail.IsDisposable(email)) return (FreeTrialMessages.Create(FreeTrialMessages.DisposableEmail), "blocked_disposable");
        if (options.CheckVpn && await VpnRefusalAsync(db, userId, options.RecordEvents, ct) is { } vpn) return (vpn, null);
        return (null, null);
    }

    internal async Task<(FreeTrialAccount? Account, ApiException? Transient)> EnsureCoreAsync(
        LearnerDbContext db, string userId, FreeTrialSignals signals, EnsureOptions options, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var oneTime = FreeTrialMode.IsOneTime(now);
        var existing = await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (existing is not null && (!oneTime || !await NeedsReevaluationAsync(db, existing, now, options.Force, ct))) return (existing, null);
        if (existing is null && !oneTime) return (null, null);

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
        var verified = auth?.EmailVerifiedAt is not null;
        var ipHash = HashIdentifier(signals.IpAddress);
        var devices = DevicesOf(signals);
        var emailHash = HashIdentifier(FreeTrialEmail.Canonical(email));
        var policyState = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);

        // Order of evaluation (owner specification): mode and dates (above) > verified account and VPN > duplicates and devices > explicit denial >
        // allowance rules > the one-time grant. An account the policy still excludes never meets a verification or VPN message.
        var transient = (Transient: (ApiException?)null, Kind: (string?)null);
        if (existing is not null)
        {
            var pre = await DecideAsync(db, userId, email, emailHash, signals, devices, existing.DeviceCleared, user.AuthAccountId, ipHash, now, policyState, locked: false, ct);
            if (pre.Grant) transient = await TransientAsync(db, userId, email, verified, options, ct);
        }
        else
        {
            transient = await TransientAsync(db, userId, email, verified, options, ct);
        }

        if (transient.Transient is not null)
        {
            if (options.RecordEvents)
            {
                if (transient.Kind is not null) AddEvent(db, userId, transient.Kind, null, ipHash, devices.Client, now);
                await db.SaveChangesAsync(ct);
            }
            return (null, transient.Transient);
        }

        await using var transaction = await BeginLockedAsync(db, userId, ct);
        var row = await db.FreeTrialAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (row is not null && !IsReevaluable(row))
        {
            db.Entry(row).State = EntityState.Detached;
            return (row, null);
        }

        var verdict = await DecideAsync(db, userId, email, emailHash, signals, devices, row?.DeviceCleared ?? false, user.AuthAccountId, ipHash, now, policyState, locked: true, ct);

        // Explicit claim only (owner briefs 10 and 11 Dec 2026): a NEW wallet is created only by the learner's own POST /v1/free-trial/claim (or an
        // audited administrator action), never by a side route such as a status read, the catalogue, the dashboard, module navigation or an activity
        // start. This holds whatever the Turnstile switches say, so turning the claim challenge off never lets a plain page view grant credits.
        // Nothing is stored; the Centre's "Start My Free Practice" button makes the claim.
        if (verdict.Grant && options.Source == FreeTrialGrantSources.Auto && !signals.ClaimVerified)
        {
            return (null, null);
        }

        // A learner's own claim waits while new grants are paused or a daily/monthly claim limit is reached. Never stored: the learner claims
        // normally after the reset, so nobody is permanently denied by a limit (owner directive 9 Dec 2026). An administrator's grant is never limited.
        if (verdict.Grant && options.Source == FreeTrialGrantSources.Auto
            && await FreeTrialLimits.ClaimRestrictionAsync(db, now, locked: true, ct) is { } claimRestriction)
        {
            return (null, claimRestriction);
        }

        // Never grant an empty or unusable trial: a learner whose profession has no approved, published item yet is simply not granted (not stored).
        if (verdict.Grant && !await HasUsableContentAsync(db, userId, ct))
        {
            if (options.RecordEvents)
            {
                AddEvent(db, userId, "blocked_no_content", null, ipHash, devices.Client, now);
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
            }
            return (null, FreeTrialMessages.Create(FreeTrialMessages.NoContent));
        }

        var isNew = row is null;
        var wasGrantable = verdict.Grant;
        if (row is null)
        {
            row = new FreeTrialAccount { Id = NewId("fta"), UserId = userId, CreatedAt = now };
            db.FreeTrialAccounts.Add(row);
        }

        row.Status = verdict.Status;
        row.ReasonCodes = verdict.Reasons.Count == 0 ? null : Fit(string.Join(",", verdict.Reasons), 400);
        row.EmailHash = emailHash ?? row.EmailHash;
        row.DeviceHash = devices.Client ?? row.DeviceHash;
        row.FingerprintHash = devices.Print ?? row.FingerprintHash;
        row.IpHash = ipHash ?? row.IpHash;
        row.EvidenceJson = verdict.Evidence.Count == 0 ? null : JsonSerializer.Serialize(verdict.Evidence, Json);
        row.PolicyVersion = policyState.Version;
        row.UpdatedAt = now;
        if (wasGrantable) Allocate(db, row, now, options.Actor, options.Source);

        // A claim records the devices that were present (a confirmed claim device is what later accounts are compared with), in the same
        // transaction as the grant, so two accounts claiming from one device at the same moment can never both be granted.
        await UpsertDeviceLinksAsync(db, userId, devices, claim: wasGrantable, now, ct);
        if (isNew || wasGrantable) AddEvent(db, userId, $"claim_{row.Status}", row.ReasonCodes, ipHash, devices.Client, now);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        db.Entry(row).State = EntityState.Detached;
        return (row, null);
    }

    /// <summary>The verdict a claim would reach, computed in memory for a status read. Writes nothing, takes no lock, grants nothing. Null for an unknown account.</summary>
    private async Task<Verdict?> PreviewVerdictAsync(LearnerDbContext db, string userId, FreeTrialSignals signals, bool deviceCleared, DateTimeOffset now, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.Email, u.AuthAccountId }).FirstOrDefaultAsync(ct);
        if (user is null) return null;
        var authEmail = user.AuthAccountId is null
            ? null
            : await db.ApplicationUserAccounts.AsNoTracking().Where(a => a.Id == user.AuthAccountId).Select(a => a.Email).FirstOrDefaultAsync(ct);
        var email = authEmail ?? user.Email;
        var policyState = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);
        return await DecideAsync(db, userId, email, HashIdentifier(FreeTrialEmail.Canonical(email)), signals, DevicesOf(signals), deviceCleared,
            user.AuthAccountId, HashIdentifier(signals.IpAddress), now, policyState, locked: false, ct);
    }

    /// <summary>Judges one learner with every protection and rule, in the specified order. Read-only; <paramref name="locked"/> takes the device locks of the current transaction.</summary>
    private async Task<Verdict> DecideAsync(
        LearnerDbContext db, string userId, string? email, string? emailHash, FreeTrialSignals signals, Devices devices, bool deviceCleared,
        string? authAccountId, string? ipHash, DateTimeOffset now, FreeTrialPolicyState policyState, bool locked, CancellationToken ct)
    {
        var reasons = new List<string>();
        var evidence = new Dictionary<string, object?>();

        // 1. Protections that need no judgement: the same mailbox, an administrator's link, a confirmed same device.
        if (emailHash is not null)
        {
            var sameMailbox = await db.FreeTrialAccounts.AsNoTracking()
                .Where(a => a.EmailHash == emailHash && a.UserId != userId && a.Allocated > 0)
                .Select(a => a.UserId).Take(10).ToListAsync(ct);
            if (sameMailbox.Count > 0)
            {
                reasons.Add(FreeTrialReasons.SameMailbox);
                evidence["sameMailboxAccounts"] = sameMailbox;
            }
        }

        var linked = await LinkedWithHistoryAsync(db, userId, policyState.Policy, now, ct);
        if (linked.Count > 0)
        {
            reasons.Add(FreeTrialReasons.LinkedAccount);
            evidence["linkedAccounts"] = linked;
        }

        if (locked) await LockDevicesAsync(db, devices, ct);
        var sharedDevice = await SharedDeviceAccountsAsync(db, userId, devices, signals.DeviceId, authAccountId, ct);
        if (sharedDevice.Count > 0)
        {
            evidence["sharedDeviceAccounts"] = sharedDevice;
            if (Tunables.FreeTrialDeviceReview.Value && !deviceCleared) reasons.Add(FreeTrialReasons.SharedDevice);
        }

        // Evidence only, never a refusal: a shared network address or a weak browser fingerprint is not proof of the same person.
        if (ipHash is not null)
        {
            var since = now.AddDays(-Tunables.FreeTrialIpWindowDays.Value);
            var sameNetwork = (await db.FreeTrialAccounts.AsNoTracking()
                    .Where(a => a.IpHash == ipHash && a.UserId != userId && a.Allocated > 0)
                    .Select(a => a.CreatedAt).Take(200).ToListAsync(ct))
                .Count(at => at >= since);
            if (sameNetwork > 0) evidence["sameNetworkTrials"] = sameNetwork;
        }
        if (devices.Print is not null)
        {
            var samePrint = await db.FreeTrialAccounts.AsNoTracking()
                .Where(a => a.FingerprintHash == devices.Print && a.UserId != userId && a.Allocated > 0)
                .Select(a => a.UserId).Take(20).ToListAsync(ct);
            if (samePrint.Count > 0) evidence["sharedBrowserAccounts"] = samePrint;
        }

        if (reasons.Count > 0) return new Verdict(FreeTrialStatuses.Denied, reasons, evidence);

        // 2. An explicit override: a denial always wins; an allow lifts only the commercial and date rules below (never the protections above).
        var action = await OverrideActionAsync(db, userId, email, ct);
        if (action == FreeTrialOverride.Deny) return new Verdict(FreeTrialStatuses.Denied, [FreeTrialReasons.OverrideDeny], evidence);
        if (action == FreeTrialOverride.Allow) return new Verdict(FreeTrialStatuses.Granted, [FreeTrialReasons.OverrideAllow], evidence);

        // 3. The saved policy (or the built-in strict default until one is saved).
        var facts = (await FreeTrialFactsLoader.LoadAsync(db, now, [userId], ct)).GetValueOrDefault(userId);
        if (facts is null) return new Verdict(FreeTrialStatuses.NotOffered, [], evidence);
        var boundary = FreeTrialPolicyRules.NewAccountsBoundary(policyState.Policy, FreeTrialPolicyStore.ActivatedAt());
        var eligibility = FreeTrialPolicyRules.Evaluate(policyState.Policy, facts, now, boundary);
        return eligibility.Eligible
            ? new Verdict(FreeTrialStatuses.Granted, [], evidence)
            : new Verdict(FreeTrialReasons.StatusFor(eligibility.Reasons), eligibility.Reasons.ToList(), evidence);
    }

    /// <summary>Accounts an administrator linked that already hold the trial, or that the saved policy excludes for a commercial reason (paid access, weekly use, a sample).</summary>
    private static async Task<List<string>> LinkedWithHistoryAsync(LearnerDbContext db, string userId, FreeTrialPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        var linked = await LinkedUserIdsAsync(db, userId, ct);
        if (linked.Count == 0) return [];
        var holders = (await db.FreeTrialAccounts.AsNoTracking()
            .Where(a => linked.Contains(a.UserId) && a.Allocated > 0).Select(a => a.UserId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var facts = await FreeTrialFactsLoader.LoadAsync(db, now, linked, ct);
        var result = new List<string>();
        foreach (var other in linked)
        {
            if (holders.Contains(other)) { result.Add(other); continue; }
            if (facts.TryGetValue(other, out var f)
                && FreeTrialPolicyRules.Evaluate(policy, f, now, null).Reasons.Any(r => CommercialReasons.Contains(r, StringComparer.Ordinal)))
            {
                result.Add(other);
            }
        }
        return result;
    }

    /// <summary>The explicit override that applies to the account: by account id, or by its email address. A denial wins over an allow.</summary>
    internal static async Task<string?> OverrideActionAsync(LearnerDbContext db, string userId, string? email, CancellationToken ct)
    {
        var key = FreeTrialPolicyStore.EmailKey(email);
        var actions = await db.FreeTrialOverrides.AsNoTracking()
            .Where(o => o.UserId == userId || (key != string.Empty && o.EmailKey == key))
            .Select(o => o.Action).ToListAsync(ct);
        if (actions.Contains(FreeTrialOverride.Deny)) return FreeTrialOverride.Deny;
        return actions.Contains(FreeTrialOverride.Allow) ? FreeTrialOverride.Allow : null;
    }

    // ── Durable device links ────────────────────────────────────────────────────────────────────────────────

    private static async Task LockDevicesAsync(LearnerDbContext db, Devices devices, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql() || db.Database.CurrentTransaction is null) return;
        // Sorted, so two claims that share more than one device always lock in the same order and can never deadlock.
        foreach (var key in new[] { devices.Server is null ? null : $"free-trial-dev:server:{devices.Server}", devices.Client is null ? null : $"free-trial-dev:client:{devices.Client}" }
                     .Where(k => k is not null).OrderBy(k => k, StringComparer.Ordinal))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", ct);
        }
    }

    /// <summary>
    /// The other accounts that already claimed the trial from the same CONFIRMED device (the server-issued cookie or the app's persistent device
    /// id), plus accounts that signed in with the same app install and hold a trial. A shared IP address or browser fingerprint is never a match.
    /// </summary>
    private async Task<List<string>> SharedDeviceAccountsAsync(
        LearnerDbContext db, string userId, Devices devices, string? rawClientId, string? authAccountId, CancellationToken ct)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (devices.Server is not null)
        {
            ids.UnionWith(await db.FreeTrialDeviceLinks.AsNoTracking()
                .Where(l => l.Claim && l.Kind == FreeTrialDeviceLink.KindServer && l.Hash == devices.Server && l.UserId != userId)
                .Select(l => l.UserId).Take(20).ToListAsync(ct));
        }
        if (devices.Client is not null)
        {
            ids.UnionWith(await db.FreeTrialDeviceLinks.AsNoTracking()
                .Where(l => l.Claim && l.Kind == FreeTrialDeviceLink.KindClient && l.Hash == devices.Client && l.UserId != userId)
                .Select(l => l.UserId).Take(20).ToListAsync(ct));
        }
        if (!string.IsNullOrWhiteSpace(rawClientId))
        {
            // The same app install signed in to another account that holds a trial (a wallet granted without a recorded claim device).
            var authIds = await db.RefreshTokenRecords.AsNoTracking()
                .Where(t => t.DeviceId == rawClientId && t.ApplicationUserAccountId != authAccountId)
                .Select(t => t.ApplicationUserAccountId).Distinct().Take(20).ToListAsync(ct);
            if (authIds.Count > 0)
            {
                var holders = await (from u in db.Users.AsNoTracking()
                                     join a in db.FreeTrialAccounts.AsNoTracking() on u.Id equals a.UserId
                                     where u.AuthAccountId != null && authIds.Contains(u.AuthAccountId) && a.Allocated > 0 && u.Id != userId
                                     select u.Id).Take(20).ToListAsync(ct);
                ids.UnionWith(holders);
            }
        }
        return ids.ToList();
    }

    /// <summary>Writes or refreshes the account's device links. Server and client devices count as claim devices only when <paramref name="claim"/>; the fingerprint is evidence only.</summary>
    internal static async Task UpsertDeviceLinksAsync(LearnerDbContext db, string userId, Devices devices, bool claim, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var (kind, hash) in new[] { (FreeTrialDeviceLink.KindServer, devices.Server), (FreeTrialDeviceLink.KindClient, devices.Client), (FreeTrialDeviceLink.KindPrint, devices.Print) })
        {
            if (hash is null) continue;
            var isClaim = claim && kind != FreeTrialDeviceLink.KindPrint;
            var link = await db.FreeTrialDeviceLinks.FirstOrDefaultAsync(l => l.UserId == userId && l.Kind == kind && l.Hash == hash, ct);
            if (link is null)
            {
                db.FreeTrialDeviceLinks.Add(new FreeTrialDeviceLink
                {
                    Id = NewId("ftd"), UserId = userId, Kind = kind, Hash = hash, Claim = isClaim, FirstSeenAt = now, LastSeenAt = now, SeenCount = 1,
                });
            }
            else
            {
                if (isClaim) link.Claim = true;
                // A write at most once an hour per device, so ordinary use never turns into a stream of updates.
                if (isClaim || link.LastSeenAt <= now.AddHours(-1))
                {
                    link.LastSeenAt = now;
                    link.SeenCount++;
                }
            }
        }
    }

    /// <summary>
    /// Consumption-time device check: a granted account that is used on a confirmed device another account claimed its trial from is refused on
    /// that device only (the original account keeps its wallet). Skipped when support cleared a false match.
    /// </summary>
    private async Task<bool> SharedDeviceBlocksAsync(LearnerDbContext db, FreeTrialAccount account, FreeTrialSignals signals, CancellationToken ct)
    {
        if (!Tunables.FreeTrialDeviceReview.Value || account.DeviceCleared) return false;
        var devices = DevicesOf(signals);
        if (devices.Server is null && devices.Client is null) return false;
        var shared = await SharedDeviceAccountsAsync(db, account.UserId, devices, null, null, ct);
        return shared.Count > 0;
    }

    /// <summary>True when the learner's profession has at least one approved, published, active item: an empty or unusable trial is never granted.</summary>
    internal static async Task<bool> HasUsableContentAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, ct);
        var rows = await db.FreeTrialContentItems.AsNoTracking()
            .Where(i => i.Active && i.QualityApproved && (i.ProfessionId == "all" || (profession != null && i.ProfessionId == profession)))
            .ToListAsync(ct);
        return (await FilterPublishedAsync(db, rows, ct)).Count > 0;
    }

    /// <summary>The one allocation of a wallet. Its ledger key is unique per account, so a race or a second approval can never allocate twice.</summary>
    internal static void Allocate(LearnerDbContext db, FreeTrialAccount account, DateTimeOffset now, FreePracticeActor? actor, string source = FreeTrialGrantSources.Auto)
    {
        var allocation = Tunables.FreeTrialAllocation.Value;
        account.Status = FreeTrialStatuses.Granted;
        account.Allocated = allocation;
        account.Balance = allocation;
        account.GrantedAt = now;
        account.GrantSource = source;
        // Optional validity (default none): stamped once at the grant. A later change of the setting never shortens an existing wallet.
        var validityDays = Tunables.FreeTrialValidityDays.Value;
        account.ExpiresAt = validityDays > 0 ? now.AddDays(validityDays) : null;
        account.UpdatedAt = now;
        AddLedger(db, account, FreeTrialLedgerKinds.Allocation, allocation, null, $"allocation:{account.UserId}", "trial_granted", actor, now);
    }

    /// <summary>Grants the welcome allocation to one learner from an administrator's action (single or bulk) through the same engine the learner's own claim uses.</summary>
    public async Task<FreeTrialGrantResult> GrantAsync(LearnerDbContext db, string userId, FreeTrialGrantRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!FreeTrialMode.IsOneTime(now)) return new FreeTrialGrantResult(false, "trial_off", []);
        var before = await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (before is { Allocated: > 0 }) return new FreeTrialGrantResult(false, "already_granted", []);

        var (account, transient) = await EnsureCoreAsync(
            db, userId, new FreeTrialSignals(null, null, null),
            new EnsureOptions(request.Source, request.Actor, CheckVpn: false, RecordEvents: false, Force: true), ct);
        if (transient is not null)
        {
            return new FreeTrialGrantResult(false, transient.ErrorCode switch
            {
                FreeTrialMessages.EmailUnverified => "email_unverified",
                FreeTrialMessages.DisposableEmail => "disposable_email",
                FreeTrialMessages.NoContent => "no_content",
                _ => "refused",
            }, []);
        }
        if (account is null) return new FreeTrialGrantResult(false, "not_learner", []);
        var reasons = (account.ReasonCodes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries);
        return account is { Status: FreeTrialStatuses.Granted, Allocated: > 0 }
            ? new FreeTrialGrantResult(true, "granted", reasons)
            : new FreeTrialGrantResult(false, account.Status, reasons);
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
        var mode = FreeTrialMode.Effective(now);
        var live = string.Equals(mode, FreeTrialMode.OneTime, StringComparison.Ordinal);
        var promo = FreeTrialMode.LivePromo(now) is { } p ? new FreeTrialPromoView(p.Title, p.Text, p.EndsAt) : null;
        var threshold = Tunables.FreeTrialLowBalanceThreshold.Value;
        var redemptionOn = Tunables.FreeTrialRedemptionEnabled.Value;

        FreeTrialStatusResponse Build(string state, FreeTrialAccount? account, FreeTrialActiveAttemptView? active, string? code, IEnumerable<string>? reasonCodes = null)
        {
            // Incident hotfix 11 Dec 2026: "not offered" says why in plain terms (live paid course / past paid access / any other policy rule).
            string? reason = null;
            if (state == "not_offered")
            {
                var codes = (reasonCodes ?? (account?.ReasonCodes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)).ToList();
                reason = codes.Contains(FreeTrialReasons.PaidActive, StringComparer.Ordinal) ? "paid_active"
                    : codes.Contains(FreeTrialReasons.PaidPast, StringComparer.Ordinal) ? "paid_past"
                    : "other";
                code ??= reason switch
                {
                    "paid_active" => FreeTrialMessages.NotOfferedActive,
                    "paid_past" => FreeTrialMessages.NotOfferedPast,
                    _ => FreeTrialMessages.NotOfferedOther,
                };
            }
            var balance = account?.Balance ?? 0;
            var (title, message) = code is null ? ((string?)null, (string?)null) : FreeTrialMessages.Text(code, balance);
            return new FreeTrialStatusResponse(
                mode, live, state,
                account is { Allocated: > 0 } ? account.Allocated : Tunables.FreeTrialAllocation.Value,
                balance, account?.Reserved ?? 0, account?.Spent ?? 0,
                FreeTrialMode.Skills.Select(s => new FreeTrialSkillCost(s, FreeTrialMode.Label(s), FreeTrialMode.CostOf(s),
                    state == "granted" && balance >= FreeTrialMode.CostOf(s) && redemptionOn && FreeTrialLimits.SkillEnabled(s),
                    Paused: !FreeTrialLimits.SkillEnabled(s))).ToList(),
                threshold,
                state == "granted" && balance > 0 && balance <= threshold,
                Tunables.FreeTrialUpgradeUrl.Value,
                Tunables.FreeTrialSupportUrl.Value,
                promo, active, title, message,
                account?.ExpiresAt,
                !redemptionOn,
                reason);
        }

        if (!live) return Build("unavailable", null, null, null);

        var role = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Role).FirstOrDefaultAsync(ct);
        if (!string.Equals(role, ApplicationUserRoles.Learner, StringComparison.Ordinal)) return Build("not_learner", null, null, null);

        // A Listening or Reading test that is over (submitted, abandoned or out of time) is settled before the wallet is read, so the balance never
        // lags behind the ledger (bug report 12 Dec 2026).
        foreach (var hold in await OpenReservationsAsync(db, userId, ct))
        {
            if (await IsObjectiveDoneAsync(db, hold, now, ct))
                await SettleAsync(hold.AttemptKey, hold.ActiveUntil <= now ? "time_elapsed" : "attempt_finished", ct);
        }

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
                    FreeTrialMessages.NoContent => "no_content",
                    FreeTrialMessages.GrantsPaused => "grants_paused",
                    FreeTrialMessages.Deferred => "deferred",
                    FreeTrialMessages.VpnCheckUnavailable => "deferred",
                    _ => "disposable_email",
                };
                return Build(state, null, null, transient.ErrorCode);
            }
            account = row;
        }
        else
        {
            account = await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);

            // Incident hotfix 11 Dec 2026 (status first): a READ never stores or grants anything, but it must still tell the truth about
            // eligibility. A learner with no wallet (or only a stale "not offered" row) is judged by the same engine in memory, so a paid or
            // excluded learner sees the right message without any claim or security check, and only an eligible one sees "unclaimed".
            if (account is null || IsReevaluable(account))
            {
                var preview = await PreviewVerdictAsync(db, userId, signals ?? CurrentSignals(), account?.DeviceCleared ?? false, now, ct);
                if (preview is not null)
                {
                    var rs = preview.Reasons;
                    if (preview.Grant) return Build("unclaimed", null, null, null);
                    return preview.Status switch
                    {
                        FreeTrialStatuses.Redeemed => Build("redeemed", null, null, FreeTrialMessages.Redeemed),
                        FreeTrialStatuses.NotOffered => Build("not_offered", null, null, null, rs),
                        FreeTrialStatuses.Denied when rs.Contains(FreeTrialReasons.SharedDevice, StringComparer.Ordinal) => Build("shared_device", null, null, FreeTrialMessages.SharedDevice),
                        FreeTrialStatuses.Denied when rs.Contains(FreeTrialReasons.OverrideDeny, StringComparer.Ordinal) => Build("disabled", null, null, FreeTrialMessages.Disabled),
                        FreeTrialStatuses.Denied => Build("denied", null, null, FreeTrialMessages.NotAvailable),
                        _ => Build("unclaimed", null, null, null),
                    };
                }
            }
        }

        if (account is null) return Build("unclaimed", null, null, null);

        var reasons = account.ReasonCodes ?? string.Empty;
        switch (account.Status)
        {
            case FreeTrialStatuses.PendingReview: return Build("pending_review", account, null, FreeTrialMessages.UnderReview);
            case FreeTrialStatuses.Denied when reasons.Contains(FreeTrialReasons.SharedDevice, StringComparison.Ordinal):
                return Build("shared_device", account, null, FreeTrialMessages.SharedDevice);
            case FreeTrialStatuses.Denied when reasons.Contains(FreeTrialReasons.OverrideDeny, StringComparison.Ordinal):
                return Build("disabled", account, null, FreeTrialMessages.Disabled);
            case FreeTrialStatuses.Denied: return Build("denied", account, null, FreeTrialMessages.NotAvailable);
            case FreeTrialStatuses.Redeemed: return Build("redeemed", account, null, FreeTrialMessages.Redeemed);
            case FreeTrialStatuses.NotOffered: return Build("not_offered", account, null, null);
        }

        // An administrator disabled this account after it was granted: its balance and history are kept, nothing new can start.
        if (await OverrideActionAsync(db, userId, null, ct) == FreeTrialOverride.Deny) return Build("disabled", account, null, FreeTrialMessages.Disabled);

        var open = await OpenReservationsAsync(db, userId, ct);
        var blocking = await FirstBlockingAsync(db, open, null, now, ct);
        var activeView = blocking is null
            ? null
            : new FreeTrialActiveAttemptView(blocking.Skill, blocking.ContentId,
                await ResumeUrlAsync(db, blocking, ct),
                blocking.CreatedAt, blocking.ActiveUntil);

        // Never "exhausted" while credits are held: a held attempt may still be refunded.
        var exhausted = account.Balance <= 0 && account.Reserved <= 0;
        if (exhausted) return Build("exhausted", account, activeView, FreeTrialMessages.Exhausted);
        // Optional expiry: the unspent balance and history are kept; nothing new can start. An attempt already started finishes on its held credits.
        if (account.ExpiresAt is { } expires && now >= expires) return Build("expired", account, activeView, FreeTrialMessages.Expired);
        return Build("granted", account, activeView, null);
    }

    public async Task<FreeTrialCatalogResponse> GetCatalogAsync(string userId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        // Incident hotfix 11 Dec 2026: the catalogue is a READ. It never claims (the claim carries the security check), so it can never create a
        // wallet or a "not offered" row as a side effect.
        var status = await BuildStatusAsync(db, userId, null, claim: false, ct);
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, ct);
        if (!status.Live) return new FreeTrialCatalogResponse(status, profession, []);

        var rows = await db.FreeTrialContentItems.AsNoTracking()
            .Where(i => i.Active && i.QualityApproved && (i.ProfessionId == "all" || (profession != null && i.ProfessionId == profession)))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Title)
            .ToListAsync(ct);
        rows = await FilterPublishedAsync(db, rows, ct);
        // Every held attempt keeps its way back here, also after its window ended (it no longer blocks, but the credits are still on it).
        var held = await OpenReservationsAsync(db, userId, ct);
        var resume = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var h in held) resume[h.Id] = await ResumeUrlAsync(db, h, ct);

        var skills = FreeTrialMode.Skills.Select(skill =>
        {
            var cost = FreeTrialMode.CostOf(skill);
            var items = rows.Where(r => r.Skill == skill)
                .GroupBy(r => r.ContentId).Select(g => g.OrderBy(r => r.ProfessionId == "all" ? 1 : 0).First())
                .Take(FreeTrialMode.CatalogMax(skill))
                .Select(r =>
                {
                    var hold = held.Where(h => h.Skill == skill && h.ContentId == NormalizeContentId(skill, r.ContentId)).OrderByDescending(h => h.CreatedAt).FirstOrDefault();
                    var url = (hold is null ? null : resume.GetValueOrDefault(hold.Id)) ?? FreeTrialMode.LearnerUrl(skill, r.ContentId);
                    return new FreeTrialCatalogItem(r.Id, r.ContentId, r.Title, url, cost,
                        status.Costs.FirstOrDefault(c => c.Skill == skill)?.Affordable ?? false, hold is not null);
                })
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

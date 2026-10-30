using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

// Website practice of the Full Course / Crash bundles (owner brief 28 Oct 2026, docs/FULL-CRASH-BUNDLES-2026-10-29.md
// section 2). No new balance engine: one ordinary lot per order under the SAME plan source the course gift uses, so
// refund (ReverseGrantsAsync), park/unpark, expiry and the orphan sweep keep working without knowing about bundles.
public sealed partial class AiPackageCreditService
{
    private const string SiteReferenceSuffix = ":site";
    private const string SiteListeningReadingSuffix = ":site-lr";

    // ReferenceId is varchar(128): fit the readable part so the suffix always survives.
    private static string BundleReference(string value, string suffix)
        => AddonGrantProcessor.FitDatabaseKey(value, 128 - suffix.Length) + suffix;

    public async Task<bool> GrantPlanWebsitePracticeAsync(
        string userId,
        string planCode,
        string planName,
        int writing,
        int speaking,
        int listening,
        int reading,
        string referenceId,
        DateTimeOffset? expiresAt,
        string sourceReferenceId,
        DateTimeOffset? validFrom,
        bool includeListeningReading,
        CancellationToken ct,
        IReadOnlyCollection<string>? replacedSourceReferenceIds = null)
    {
        if (string.IsNullOrWhiteSpace(userId)
            || string.IsNullOrWhiteSpace(planCode)
            || string.IsNullOrWhiteSpace(referenceId)
            || string.IsNullOrWhiteSpace(sourceReferenceId)
            || UltimateCoursePolicy.IsUltimatePlanCode(planCode))
        {
            return false;
        }

        // Paper-Based withholds ONLY the Listening/Reading exams; everything else is granted.
        listening = includeListeningReading ? Math.Max(0, listening) : 0;
        reading = includeListeningReading ? Math.Max(0, reading) : 0;
        writing = Math.Max(0, writing);
        speaking = Math.Max(0, speaking);
        if (writing + speaking + listening + reading == 0)
        {
            return false;
        }

        var replaced = new List<string>();
        if (replacedSourceReferenceIds is { Count: > 0 })
        {
            replaced.AddRange(replacedSourceReferenceIds
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                .Select(candidate => AddonGrantProcessor.FitDatabaseKey(candidate))
                .Distinct(StringComparer.Ordinal));
        }

        var source = AddonGrantProcessor.FitDatabaseKey(sourceReferenceId);
        var lotReference = BundleReference(referenceId, SiteReferenceSuffix);

        return await InLedgerTransactionAsync<bool>(async () =>
        {
            var account = await GetOrCreateAccountAsync(userId, ct);
            var now = DateTimeOffset.UtcNow;
            await ExpireIfNeededAsync(account, now, ct);
            if (await TransactionExistsAsync(userId, lotReference, AiPackageCreditReason.Purchase, ct)
                || await BundleWebsiteGrantExistsAsync(userId, source, ct))
            {
                return false;
            }

            var creditsPerActivity = AiGradingCreditCost.CreditsPerWritingOrSpeakingActivity;
            var writingCredits = writing * creditsPerActivity;
            var speakingCredits = speaking * creditsPerActivity;
            var listeningExams = listening;
            var readingExams = reading;

            var rolledOver = 0;
            if (replaced.Count > 0)
            {
                var previous = await RollOverReplacedWebsiteLotsAsync(account, replaced, source, expiresAt, ct);
                rolledOver = previous.Rows;
                writingCredits = Math.Max(0, writingCredits - previous.WritingCredits);
                speakingCredits = Math.Max(0, speakingCredits - previous.SpeakingCredits);
                listeningExams = Math.Max(0, listeningExams - previous.Listening);
                readingExams = Math.Max(0, readingExams - previous.Reading);
            }

            if (writingCredits + speakingCredits + listeningExams + readingExams == 0)
            {
                // The new tier adds nothing website-side: only the carried-over lots moved.
                await db.SaveChangesAsync(ct);
                return rolledOver > 0;
            }

            AddWebsiteLot(
                account,
                planCode,
                $"{planName} website practice",
                writingCredits,
                speakingCredits,
                listeningExams,
                readingExams,
                lotReference,
                source,
                validFrom ?? now,
                expiresAt,
                now);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public async Task<bool> EnsureBundleListeningReadingAsync(string userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        var examMode = await db.Goals.AsNoTracking()
            .Where(goal => goal.UserId == userId)
            .Select(goal => goal.TargetExamMode)
            .FirstOrDefaultAsync(ct);
        if (!CourseBundlePolicy.IsComputerExamMode(examMode))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var live = await db.Subscriptions.AsNoTracking()
            .Where(subscription => subscription.UserId == userId
                && subscription.PlanId != Subscription.StandaloneAddonPlanId
                && (subscription.Status == SubscriptionStatus.Active
                    || subscription.Status == SubscriptionStatus.Trial
                    || subscription.Status == SubscriptionStatus.FreezeRequested)
                && subscription.StartedAt <= now
                && (subscription.ExpiresAt == null || subscription.ExpiresAt > now))
            .ToListAsync(ct);

        var granted = false;
        foreach (var subscription in live)
        {
            var counts = await CourseBundleFulfilment.LoadCountsAsync(db, subscription.PlanVersionId, subscription.PlanId, ct);
            if (counts is null
                || UltimateCoursePolicy.IsUltimatePlanCode(counts.Code)
                || counts.Listening + counts.Reading <= 0)
            {
                continue;
            }

            var sources = AiPackageCreditSources.PlanKeys(subscription.Id, subscription.PlanId).ToList();
            var siteRows = await db.AiPackageCreditTransactions.AsNoTracking()
                .Where(row => row.UserId == userId
                    && row.Reason == AiPackageCreditReason.Purchase
                    && row.SourceReferenceId != null
                    && sources.Contains(row.SourceReferenceId)
                    && row.ReferenceId != null
                    && (row.ReferenceId.EndsWith(SiteReferenceSuffix) || row.ReferenceId.EndsWith(SiteListeningReadingSuffix)))
                .Select(row => new { row.SourceReferenceId, row.ListeningTestsDelta, row.ReadingTestsDelta })
                .ToListAsync(ct);

            // No website grant yet: the order's own fulfilment has not run, and it will include Listening/Reading itself.
            // Any row that carried an exam means the learner already has them (consumed or not).
            if (siteRows.Count == 0 || siteRows.Any(row => row.ListeningTestsDelta > 0 || row.ReadingTestsDelta > 0))
            {
                continue;
            }

            var source = siteRows[0].SourceReferenceId!;
            var reference = BundleReference(source, SiteListeningReadingSuffix);
            var added = await InLedgerTransactionAsync<bool>(async () =>
            {
                var account = await GetOrCreateAccountAsync(userId, ct);
                var grantNow = DateTimeOffset.UtcNow;
                await ExpireIfNeededAsync(account, grantNow, ct);
                if (await TransactionExistsAsync(userId, reference, AiPackageCreditReason.Purchase, ct))
                {
                    return false;
                }

                AddWebsiteLot(
                    account,
                    counts.Code,
                    $"{counts.Name} website Listening and Reading exams",
                    0,
                    0,
                    counts.Listening,
                    counts.Reading,
                    reference,
                    source,
                    subscription.StartedAt,
                    subscription.ExpiresAt,
                    grantNow);
                await db.SaveChangesAsync(ct);
                return true;
            }, ct);
            granted |= added;
        }

        return granted;
    }

    /// <summary>One lot plus its Purchase row. Shared by the bundle grant and the Listening/Reading top-up.</summary>
    private void AddWebsiteLot(
        AiPackageCreditAccount account,
        string planCode,
        string description,
        int writingCredits,
        int speakingCredits,
        int listening,
        int reading,
        string lotReference,
        string source,
        DateTimeOffset validFrom,
        DateTimeOffset? expiresAt,
        DateTimeOffset now)
    {
        account.ExpiredBecausePassed = false;
        account.PassedAt = null;

        AddLot(account, new AiPackageCreditLot
        {
            Id = NewId("aipkg-lot"),
            PackageId = planCode,
            PackageType = "full",
            WritingOnlyCredits = writingCredits,
            SpeakingOnlyCredits = speakingCredits,
            ListeningTestsRemaining = listening,
            ReadingTestsRemaining = reading,
            ExpiresAt = expiresAt,
            SourceReferenceId = lotReference,
            ValidFrom = validFrom,
            CreatedAt = now,
        });
        RebuildAccountFromLots(account);
        if (expiresAt is { } expiry && expiry > now)
        {
            account.ExpiresAt = Later(account.ExpiresAt, expiry);
        }

        AddTransaction(account, new AiPackageCreditTransaction
        {
            Id = NewId("aipkg-tx"),
            PackageId = planCode,
            PackageType = "full",
            WritingOnlyCreditsDelta = writingCredits,
            SpeakingOnlyCreditsDelta = speakingCredits,
            ListeningTestsDelta = listening,
            ReadingTestsDelta = reading,
            Reason = AiPackageCreditReason.Purchase,
            ReferenceId = lotReference,
            SourceReferenceId = source,
            Description = description,
            ValidFrom = validFrom,
            ExpiresAt = expiresAt,
            CreatedAt = now,
        });
    }

    /// <summary>
    /// The bundle-specific twin of <see cref="PlanGiftAlreadyGrantedAsync"/>: one website lot per order source, whichever
    /// path (checkout, proof approval, Mark as Fulfilled, admin grant) got there first. Only <c>:site</c> references count
    /// (not the <c>:site-lr</c> top-up), and a refunded grant no longer does (same reversal key ReverseOneGrantAsync writes).
    /// </summary>
    private async Task<bool> BundleWebsiteGrantExistsAsync(string userId, string source, CancellationToken ct)
    {
        // The same order is keyed "plan:" by checkout / approval / Mark as Fulfilled and "admin-package:" by an admin grant:
        // either key already holding the lot means this subscription has its website practice.
        var sources = source.StartsWith("plan:", StringComparison.Ordinal)
            ? new[] { source, "admin-package:" + source["plan:".Length..] }
            : source.StartsWith("admin-package:", StringComparison.Ordinal)
                ? new[] { source, "plan:" + source["admin-package:".Length..] }
                : new[] { source };
        var granted = await db.AiPackageCreditTransactions.AsNoTracking()
            .Where(row => row.UserId == userId
                && row.Reason == AiPackageCreditReason.Purchase
                && sources.Contains(row.SourceReferenceId!)
                && row.ReferenceId != null
                && row.ReferenceId.EndsWith(SiteReferenceSuffix))
            .Select(row => row.ReferenceId!)
            .ToListAsync(ct);
        foreach (var reference in granted)
        {
            if (!await TransactionExistsAsync(
                    userId,
                    AddonGrantProcessor.FitDatabaseKey($"grant-reverse:{reference}"),
                    AiPackageCreditReason.GrantReversed,
                    ct))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record RolledOverWebsiteGrant(int Rows, int WritingCredits, int SpeakingCredits, int Listening, int Reading);

    /// <summary>
    /// Upgrade carry-over: the replaced order's unreversed website purchases move under the new source (a cancelled
    /// subscription owns nothing, so the orphan sweep would otherwise reverse the learner's remaining balance), their lots
    /// stay live until the new subscription's expiry, and the amounts already granted are returned so the caller mints only
    /// the positive difference.
    /// </summary>
    private async Task<RolledOverWebsiteGrant> RollOverReplacedWebsiteLotsAsync(
        AiPackageCreditAccount account,
        IReadOnlyCollection<string> replacedSources,
        string newSource,
        DateTimeOffset? newExpiry,
        CancellationToken ct)
    {
        var sources = replacedSources.ToList();
        var rows = await db.AiPackageCreditTransactions
            .Where(row => row.UserId == account.UserId
                && row.Reason == AiPackageCreditReason.Purchase
                && row.SourceReferenceId != null
                && sources.Contains(row.SourceReferenceId)
                && row.ReferenceId != null
                && (row.ReferenceId.EndsWith(SiteReferenceSuffix) || row.ReferenceId.EndsWith(SiteListeningReadingSuffix)))
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return new RolledOverWebsiteGrant(0, 0, 0, 0, 0);
        }

        var reversed = (await db.AiPackageCreditTransactions.AsNoTracking()
                .Where(row => row.UserId == account.UserId
                    && row.Reason == AiPackageCreditReason.GrantReversed
                    && row.ReferenceId != null)
                .Select(row => row.ReferenceId!)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var lots = AccountLots(account);
        var moved = 0;
        var writingCredits = 0;
        var speakingCredits = 0;
        var listening = 0;
        var reading = 0;
        foreach (var row in rows)
        {
            if (reversed.Contains(AddonGrantProcessor.FitDatabaseKey($"grant-reverse:{row.ReferenceId}")))
            {
                continue;
            }

            writingCredits += row.WritingOnlyCreditsDelta;
            speakingCredits += row.SpeakingOnlyCreditsDelta;
            listening += row.ListeningTestsDelta;
            reading += row.ReadingTestsDelta;
            row.SourceReferenceId = newSource;
            if (newExpiry is { } expiry)
            {
                if (row.ExpiresAt is { } rowExpiry && rowExpiry < expiry)
                {
                    row.ExpiresAt = expiry;
                }

                foreach (var heldLot in lots)
                {
                    if (!heldLot.Expired
                        && string.Equals(heldLot.SourceReferenceId, row.ReferenceId, StringComparison.Ordinal)
                        && heldLot.ExpiresAt is { } lotExpiry
                        && lotExpiry < expiry)
                    {
                        heldLot.ExpiresAt = expiry;
                    }
                }
            }

            moved++;
        }

        if (moved > 0)
        {
            RebuildAccountFromLots(account);
        }

        return new RolledOverWebsiteGrant(moved, writingCredits, speakingCredits, listening, reading);
    }
}

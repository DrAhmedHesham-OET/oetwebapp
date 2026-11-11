using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.FreePractice;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// Writing entitlement gating. Mirrors
/// <see cref="OetLearner.Api.Services.Grammar.GrammarEntitlementService"/>
/// but reads its limit / window / enabled flag from the runtime-mutable
/// <see cref="WritingOptions"/> singleton (managed via the admin
/// endpoint <c>PUT /v1/admin/writing/options</c>).
///
/// Default behaviour (out of the box): <c>FreeTierEnabled=false</c> →
/// Writing is premium-only. Admins flip the master flag and set the
/// limit to expose Writing to free-tier learners.
public sealed class WritingEntitlementService(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlementResolver,
    IWritingOptionsProvider optionsProvider,
    IAiPackageCreditService? aiPackageCreditService = null,
    OetLearner.Api.Services.Ai.IAiCreditReservationService? creditReservations = null,
    IFreePracticeService? freePractice = null) : IWritingEntitlementService
{
    public async Task<WritingEntitlement> CheckAsync(string? userId, CancellationToken ct)
    {
        var opts = await optionsProvider.GetAsync(ct);

        if (string.IsNullOrWhiteSpace(userId))
        {
            return new WritingEntitlement(
                Allowed: false,
                Tier: "anonymous",
                Remaining: 0,
                LimitPerWindow: 0,
                WindowDays: opts.FreeTierWindowDays,
                ResetAt: null,
                Reason: "Sign in to practise writing.");
        }

        var entitlement = await entitlementResolver.ResolveAsync(userId, ct);
        if (aiPackageCreditService is not null)
        {
            var snapshot = await aiPackageCreditService.GetSnapshotAsync(userId, 0, ct);
            // Unlimited is decided BEFORE the wallet expiry, exactly as
            // DeductGradingCreditAsync / CheckGradingCreditAsync do: the unlimited
            // entitlement is sufficient, and a lapsed wallet date must not turn the
            // learner away at the start gate that the debit itself would have allowed.
            if (snapshot.WritingUnlimited)
            {
                return new WritingEntitlement(
                    Allowed: true,
                    Tier: entitlement.HasEligibleSubscription
                        ? (entitlement.IsTrial ? "trial" : "paid")
                        : "ai_package",
                    Remaining: int.MaxValue,
                    LimitPerWindow: int.MaxValue,
                    WindowDays: opts.FreeTierWindowDays,
                    ResetAt: snapshot.ExpiresAt,
                    Reason: "Catalogue unlimited writing grant.");
            }

            var expired = snapshot.ExpiredBecausePassed
                || (snapshot.ExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow);
            if (!expired)
            {
                // Remaining / LimitPerWindow are WRITING LETTERS (whole activities the pools can
                // fund), not credits: one letter costs 2 AI credits from any pool.
                var writingLettersRemaining = snapshot.AvailableWritingActivities;
                if (writingLettersRemaining > 0)
                {
                    var creditsPerLetter = AiGradingCreditCost.CreditsPerWritingOrSpeakingActivity;
                    return new WritingEntitlement(
                        Allowed: true,
                        Tier: entitlement.HasEligibleSubscription
                            ? (entitlement.IsTrial ? "trial" : "paid")
                            : "ai_package",
                        Remaining: writingLettersRemaining,
                        LimitPerWindow: writingLettersRemaining,
                        WindowDays: opts.FreeTierWindowDays,
                        ResetAt: snapshot.ExpiresAt,
                        Reason: $"{writingLettersRemaining} Writing letter(s) remaining "
                            + $"({writingLettersRemaining * creditsPerLetter} credits at {creditsPerLetter} per letter).");
                }
            }
        }

        // Final rules of 11 Nov 2026: while a Free Practice Campaign covers the account its pool is the only free allowance, so the
        // separate free-tier window grants nothing beside it (the campaign start gate runs first; a refused one is the limit state).
        if (!opts.FreeTierEnabled || await FreePracticeCoverage.SamplesStandDownAsync(db, userId, ct))
        {
            return new WritingEntitlement(
                Allowed: false,
                Tier: "free",
                Remaining: 0,
                LimitPerWindow: 0,
                WindowDays: opts.FreeTierWindowDays,
                ResetAt: null,
                Reason: "premium_required");
        }

        var now = DateTimeOffset.UtcNow;
        var windowStart = now - TimeSpan.FromDays(opts.FreeTierWindowDays);

        // Predicate matches GrammarEntitlementService — `!= null && >=`
        // is server-translatable in both Postgres and (current) SQLite EF
        // because it does not coalesce against a DateTimeOffset constant.
        var completionsInWindow = await db.Attempts
            .Where(a => a.UserId == userId
                && a.SubtestCode == "writing"
                && a.State == AttemptState.Completed
                && a.CompletedAt != null
                && a.CompletedAt >= windowStart)
            .CountAsync(ct);

        var remaining = Math.Max(0, opts.FreeTierLimit - completionsInWindow);

        var earliestCompletion = await db.Attempts
            .Where(a => a.UserId == userId
                && a.SubtestCode == "writing"
                && a.State == AttemptState.Completed
                && a.CompletedAt != null
                && a.CompletedAt >= windowStart)
            .OrderBy(a => a.CompletedAt)
            .Select(a => a.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var resetAt = earliestCompletion.HasValue
            ? earliestCompletion.Value + TimeSpan.FromDays(opts.FreeTierWindowDays)
            : (DateTimeOffset?)null;

        if (remaining <= 0)
        {
            return new WritingEntitlement(
                Allowed: false,
                Tier: "free",
                Remaining: 0,
                LimitPerWindow: opts.FreeTierLimit,
                WindowDays: opts.FreeTierWindowDays,
                ResetAt: resetAt,
                Reason: "quota_exceeded");
        }

        return new WritingEntitlement(
            Allowed: true,
            Tier: "free",
            Remaining: remaining,
            LimitPerWindow: opts.FreeTierLimit,
            WindowDays: opts.FreeTierWindowDays,
            ResetAt: resetAt,
            Reason: $"{remaining} of {opts.FreeTierLimit} free writing attempts remaining this window.");
    }

    // The grade hold derives the SAME reference (WritingCreditReferences), so a letter
    // adopts the debit taken here instead of being charged again at grading.
    public async Task<string> BuildScenarioStartReferenceIdAsync(string? userId, Guid scenarioId, CancellationToken ct)
        => WritingCreditReferences.Start(
            userId, scenarioId, await WritingCreditReferences.GradedCountAsync(db, userId, scenarioId, ct));

    public async Task<WritingStartAuthorization> AuthorizeStartAsync(string? userId, string referenceId, string? taskId, CancellationToken ct)
    {
        // Free Mocks (owner 2026-09-22; retry addendum 23 Sep: two graded
        // results) — the learner's free AI-graded Writing sample. READ-ONLY
        // here — a use is only bound when a letter is submitted for grading and
        // only counts once graded, so this eligibility GET (page mount, Retry)
        // can never burn it. Runs before the paid gate because a zero-credit learner
        // must be able to open the designated task. CheckAsync is untouched: the
        // legacy attempt flow depends on it.
        if (!string.IsNullOrWhiteSpace(userId)
            && Guid.TryParse(taskId, out var freeScenarioId)
            && await new FreeSamples.FreeSampleService(db).IsOfferedAsync(
                userId, FreeSamples.FreeSampleService.Writing, freeScenarioId.ToString("D"), ct))
        {
            await RecordStartAsync(userId, referenceId, taskId, "free_sample", charged: 0, ct);
            return new WritingStartAuthorization(true, "free_sample", false, null, null, ContentEntitlementService.FreeSampleFeedback);
        }

        // WAI-01: a refresh, resume or reopen of an attempt that is already paid
        // for is free and needs no balance. Checked BEFORE CheckAsync, which
        // would refuse the learner whose last credit paid for this very attempt.
        if (!string.IsNullOrWhiteSpace(userId)
            && aiPackageCreditService is not null
            && await aiPackageCreditService.FindGradingDebitAsync(userId, referenceId, ct) is not null)
        {
            await RecordStartAsync(userId, referenceId, taskId, "ai_package", charged: 0, ct);
            return new WritingStartAuthorization(true, "ai_package", false, null, null, null);
        }

        // Free Practice Campaign, priority 1 (after resume): one promotional unit is taken before any paid balance, which stays
        // untouched. Idempotent on the start reference, so a refresh, retry or second device never spends a second unit.
        var promo = FreePracticeGrant.NotEligible;
        if (!string.IsNullOrWhiteSpace(userId) && freePractice is not null)
        {
            promo = await freePractice.TryReserveAsync(userId, FreePracticeSkills.Writing, "computer", referenceId, ct);
            if (promo.Covered)
            {
                try
                {
                    // A zero-unit hold under the start reference: the grade adopts it and never charges a paid balance for this letter.
                    if (creditReservations is not null)
                    {
                        await creditReservations.ReserveFreePracticeAsync(
                            userId, Guid.NewGuid().ToString("N"), referenceId, "writing", ct);
                    }
                    await RecordStartAsync(userId, referenceId, taskId, "free_practice", charged: 0, ct);
                }
                catch
                {
                    // The attempt never became usable: give the free attempt back.
                    await freePractice.ReleaseAsync(referenceId, "attempt_create_failed", CancellationToken.None);
                    throw;
                }
                return new WritingStartAuthorization(true, "free_practice", false, null, null, null);
            }
        }

        var entitlement = await CheckAsync(userId, ct);
        if (!entitlement.Allowed)
        {
            // No free attempt left and no paid access: a covered account sees the free-limit answer, never the paywall.
            if (promo.CoolingDown)
            {
                throw FreePracticeLimit.Create(promo.CooldownUntil!.Value, DateTimeOffset.UtcNow, promo.Partial);
            }

            var message = entitlement.Reason switch
            {
                "premium_required" => "Writing practice requires an active subscription.",
                "quota_exceeded" => $"Free tier allows {entitlement.LimitPerWindow} writing attempts every {entitlement.WindowDays} days.",
                _ => entitlement.Reason,
            };
            return new WritingStartAuthorization(false, "none", false, entitlement.Reason, message, null);
        }

        // Unlimited (Remaining == int.MaxValue) and free-tier (Tier == "free")
        // authorise with no deduction — §12.1/§12.3: a zero balance in an
        // unrelated pool (e.g. the AI-package ledger) must not block either.
        if (entitlement.Remaining == int.MaxValue)
        {
            await RecordStartAsync(userId, referenceId, taskId, "unlimited", charged: 0, ct);
            return new WritingStartAuthorization(true, "unlimited", false, null, null, null);
        }

        if (entitlement.Tier == "free")
        {
            await RecordStartAsync(userId, referenceId, taskId, "free_tier", charged: 0, ct);
            return new WritingStartAuthorization(true, "free_tier", false, null, null, null);
        }

        // Only remaining path: a finite AI-package writing-grading credit
        // balance. This is the one case that actually spends a credit — debit
        // atomically, idempotent on referenceId (mirrors ReadingAttemptService
        // Gate 6 / CreditGateExtensions.ObjectivePaperReference): a double-tap
        // or refresh reusing the same referenceId dedupes via
        // AiPackageCreditService's own TransactionExistsAsync check and is
        // never charged twice.
        if (aiPackageCreditService is null)
        {
            await RecordStartAsync(userId, referenceId, taskId, entitlement.Tier, charged: 0, ct);
            return new WritingStartAuthorization(true, entitlement.Tier, false, null, null, null);
        }

        var debit = await aiPackageCreditService.DeductGradingCreditAsync(
            userId!, "writing", referenceId, AiGradingCreditCost.WritingExam, ct);
        if (!debit.Debited)
        {
            if (promo.CoolingDown)
            {
                throw FreePracticeLimit.Create(promo.CooldownUntil!.Value, DateTimeOffset.UtcNow, promo.Partial);
            }

            return new WritingStartAuthorization(
                false,
                "none",
                false,
                debit.ErrorCode ?? "no_ai_package_credits",
                debit.ErrorMessage ?? "You do not have enough credits to start this activity. Please purchase another package or upgrade your plan.",
                null);
        }

        await RecordStartAsync(userId, referenceId, taskId, "ai_package", debit.CreditsUsed, ct);
        return new WritingStartAuthorization(true, "ai_package", true, null, null, debit.FeedbackMessage);
    }

    /// <summary>
    /// Attempt-level entitlement/billing record persisted at the moment an
    /// attempt is actually authorised to start (§12: "Persist an
    /// attempt-level entitlement/billing record at start: attempt ID,
    /// candidate ID, Task ID, entitlement source, unlimited/finite status,
    /// charged amount, timestamp, idempotency key"). Reuses the existing
    /// AnalyticsEvents audit trail rather than a new table — no schema
    /// migration needed for a lightweight audit record. Uses the reference
    /// id as both the idempotency key and the de-facto attempt/session id,
    /// since neither the scenario (writing-v2) nor legacy task start flow
    /// has a single shared attempt entity at this layer.
    /// </summary>
    private async Task RecordStartAsync(string? userId, string referenceId, string? taskId, string source, int charged, CancellationToken ct)
    {
        // Free Practice Campaign attempt funding record: what paid for this start when the campaign did not (the campaign's own
        // starts are recorded by its gatekeeper). A no-op while the campaign is OFF.
        if (freePractice is not null && !string.IsNullOrWhiteSpace(userId) && source != "free_practice")
        {
            await freePractice.RecordFundingAsync(
                userId, FreePracticeSkills.Writing, "computer", referenceId,
                source == "free_sample" ? FreePracticeFunding.PermanentFree : FreePracticeFunding.Paid, ct);
        }

        db.AnalyticsEvents.Add(new AnalyticsEventRecord
        {
            Id = $"evt-{Guid.NewGuid():N}",
            UserId = userId ?? "",
            EventName = "writing_practice_start_authorized",
            PayloadJson = JsonSupport.Serialize(new
            {
                referenceId,
                taskId,
                entitlementSource = source,
                unlimited = source == "unlimited",
                chargedAmount = charged,
                idempotencyKey = referenceId,
            }),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}

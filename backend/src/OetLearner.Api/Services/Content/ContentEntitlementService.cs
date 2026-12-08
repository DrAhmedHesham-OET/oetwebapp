using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.FreePractice;

namespace OetLearner.Api.Services.Content;

// ═════════════════════════════════════════════════════════════════════════════
// Content entitlement service — cross-platform paper-access gate.
//
// First implementation of subscription-based access control for ContentPaper
// rows. Until this service shipped, Reading / Listening / Writing / Speaking
// papers were guarded only by JWT auth + ContentStatus.Published — there was
// no plan check anywhere in the request path.
//
// Source of truth
// ───────────────
//
//   Paper-level access tier comes from ContentPaper.TagsCsv:
//     • Tag "access:free"     → free preview, anyone authenticated may attempt
//     • Tag "free-sample"     → as access:free AND the per-paper credit debit
//                               is skipped (see FreeSampleTag)
//     • Tag "access:premium"  → requires premium entitlement (default if no tag)
//
//   Plan-level entitlement comes from BillingPlan.EntitlementsJson under a new
//   "content" key (additive — existing keys like productiveSkillReviewsEnabled
//   continue to work):
//     {
//       "productiveSkillReviewsEnabled": true,
//       "content": {
//         "tier": "premium",                                 // "free" | "premium"
//         "subtests": ["listening","reading","writing","speaking"],
//         "papers":   ["paper-id-1","paper-id-2"]            // explicit grants
//       }
//     }
//
//   Subscription eligibility comes from IEffectiveEntitlementResolver so this
//   gate follows the same latest-subscription semantics as compact AI and
//   practice gates. Subscription add-ons are not yet inspected here.
//
//   Admins always pass.
//
// Denial signal
// ─────────────
//
//   AllowAccessAsync returns a result record (matching the Conversation /
//   Pronunciation / Grammar pattern). RequireAccessAsync throws
//   ApiException.PaymentRequired("content_locked", …) so call sites can
//   stay one-liners.
// ═════════════════════════════════════════════════════════════════════════════

public interface IContentEntitlementService
{
    Task<ContentEntitlementResult> AllowAccessAsync(
        string? userId,
        ContentPaper paper,
        CancellationToken ct,
        string? mode = null);

    /// <summary>Convenience wrapper that throws <see cref="ApiException.PaymentRequired"/>
    /// when access is denied, so call sites can stay one line.</summary>
    Task RequireAccessAsync(string? userId, ContentPaper paper, CancellationToken ct, string? mode = null);

    /// <summary>True if the caller has an admin role claim. Useful when an
    /// endpoint needs to skip the gate explicitly (e.g. preview-as-admin).</summary>
    bool IsAdmin(System.Security.Claims.ClaimsPrincipal? principal);
}

public sealed record ContentEntitlementResult(
    bool Allowed,
    string Reason,            // "free_paper" | "admin" | "mock_attempt_grants" | "plan_grants_tier" | "plan_grants_subtest" | "plan_grants_paper" | "no_active_subscription" | "plan_does_not_grant"
    string? CurrentTier,      // null if anonymous-equivalent; "free"|"premium"|"trial"
    string? RequiredScope);   // e.g. "subtest:listening" | "tier:premium" | "paper:<id>"

/// <summary>Strongly-typed projection of the BillingPlan EntitlementsJson.content node.</summary>
public sealed record ContentEntitlementBundle(
    string Tier,                                  // "free" | "premium"
    IReadOnlySet<string> GrantedSubtests,         // lowercased, e.g. {"listening","reading"}
    IReadOnlySet<string> GrantedPaperIds);

public sealed class ContentEntitlementService(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlementResolver,
    IAiPackageCreditService? aiPackageCreditService = null,
    IFreePracticeService? freePractice = null,
    IFreeTrialService? freeTrial = null) : IContentEntitlementService
{
    private const string AccessFreeTag = "access:free";
    private const string AccessPremiumTag = "access:premium";

    /// <summary>Reason of a denial for an account the Free Practice Campaign covers that has no free attempt left: the start call
    /// answers it with the free-limit message, so a list must still let the learner try (never show the generic paywall).</summary>
    public const string FreePracticeLimitReason = "free_practice_limit";

    /// <summary>True when the learner may try to start this paper: paid access, a free practice attempt, or the campaign's own
    /// free-limit answer. List endpoints use this for the lock badge; the start call stays authoritative.</summary>
    public static bool MayAttempt(ContentEntitlementResult result)
        => result.Allowed || string.Equals(result.Reason, FreePracticeLimitReason, StringComparison.Ordinal);

    /// <summary>Paper tag that marks THE free-sample paper of a subtest (owner
    /// "Free Mocks" 2026-09-22). Deliberately NOT <c>access:</c>-prefixed: admin
    /// tooling rewrites every <c>access:*</c> token. Unlike <c>access:free</c>
    /// (content gate only, credits still debited) this also skips the
    /// per-paper credit debit — the server derives it from the loaded paper,
    /// never from a client flag.</summary>
    public const string FreeSampleTag = "free-sample";

    /// <summary>Attempt-start feedback for a free-sample start. The frontend
    /// matches this exact string to suppress the stale "credit used" toast.</summary>
    public const string FreeSampleFeedback = "Free sample — no credits used.";

    public static bool IsFreeSample(string? tagsCsv) => HasTag(tagsCsv, FreeSampleTag);

    public bool IsAdmin(System.Security.Claims.ClaimsPrincipal? principal)
    {
        if (principal is null) return false;
        return principal.IsInRole(ApplicationUserRoles.Admin) || principal.IsInRole("Admin");
    }

    public async Task<ContentEntitlementResult> AllowAccessAsync(
        string? userId, ContentPaper paper, CancellationToken ct, string? mode = null)
    {
        var paid = await AllowPaidAccessAsync(userId, paper, ct);
        if (paid.Allowed || freePractice is null || string.IsNullOrWhiteSpace(userId))
        {
            return paid;
        }

        // Free Practice Campaign: only where paid access said no, so a paid learner's own path is untouched. The paid check
        // never reveals a count, and neither does this: it answers "may open" or "free practice returns later". The activity's own
        // mode prices it (see GateMode): the old hardcoded "exam" priced every Speaking paper as a two-card exam.
        var gateMode = GateMode(paper, mode);
        var promo = await freePractice.GetAvailabilityAsync(userId, paper.SubtestCode, gateMode, paper.Id, ct);
        if (promo.UnitAvailable)
        {
            return new ContentEntitlementResult(
                Allowed: true, Reason: "free_practice", CurrentTier: "free", RequiredScope: null);
        }

        // An attempt already in flight on this paper keeps the paper open, but only the attempt the campaign itself paid for. The campaign took
        // that attempt's units when it started, so the window's last unit can fund an attempt whose own page read, audio and answer saves would
        // otherwise be refused by the campaign's limit state - which left the learner with an In progress attempt that could never open (owner bug
        // report, 7 Dec 2026: five usable starts out of six). Same shape as the paid-mock rule above: an attempt that has already been paid for
        // grants access to its own paper, and the start gate stays authoritative for anything new. An attempt nothing paid for is not opened here.
        if (promo.CoolingDown && await HasCampaignFundedAttemptOnPaperAsync(userId, paper, ct))
        {
            return new ContentEntitlementResult(
                Allowed: true, Reason: "free_practice_attempt", CurrentTier: "free", RequiredScope: null);
        }

        return promo.CoolingDown
            ? new ContentEntitlementResult(
                Allowed: false, Reason: FreePracticeLimitReason, CurrentTier: "free",
                RequiredScope: $"subtest:{paper.SubtestCode}")
            : paid;
    }

    /// <summary>
    /// The mode the campaign's gate prices this paper at. A caller that knows the activity passes it (a Speaking card is <c>practice</c>, a two-card
    /// exam is <c>exam</c>); a Speaking paper with no mode given is priced as one card, its cheaper use, so the read gate never demands the exam's
    /// four units for a single card. Every other skill ignores the mode. This gate only reads: the start path decides what is actually charged.
    /// </summary>
    private static string GateMode(ContentPaper paper, string? mode)
    {
        if (!string.IsNullOrWhiteSpace(mode)) return mode.Trim().ToLowerInvariant();
        return string.Equals(paper.SubtestCode, FreePracticeSkills.Speaking, StringComparison.OrdinalIgnoreCase)
            ? "practice"
            : "exam";
    }

    /// <summary>
    /// True when the campaign itself paid for an attempt this account still has open on this paper. The ledger is the proof: a start records one
    /// committed promotional row keyed by the attempt's own id (Listening and the JSON-backed papers) or, for Reading, by a key that carries the
    /// account and the paper. An open attempt the campaign never funded - and that no paid, plan, mock or free-sample rule in
    /// <see cref="AllowPaidAccessAsync"/> covers either - is not opened by this exception, so it can never become a way to reach a paper without
    /// having paid for it. Three attempt tables are read because Reading and Listening keep their authored attempts in <see cref="ReadingAttempt"/>
    /// and <see cref="ListeningAttempt"/> while the JSON-backed papers use <see cref="Attempt"/>.
    /// </summary>
    private async Task<bool> HasCampaignFundedAttemptOnPaperAsync(string userId, ContentPaper paper, CancellationToken ct)
    {
        var openAttemptIds = new List<string>(3);

        openAttemptIds.AddRange(await db.ReadingAttempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.PaperId == paper.Id && a.Status == ReadingAttemptStatus.InProgress)
            .Select(a => a.Id).Take(20).ToListAsync(ct));

        openAttemptIds.AddRange(await db.ListeningAttempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.PaperId == paper.Id && a.Status == ListeningAttemptStatus.InProgress)
            .Select(a => a.Id).Take(20).ToListAsync(ct));

        openAttemptIds.AddRange(await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.ContentId == paper.Id && a.State == AttemptState.InProgress)
            .Select(a => a.Id).Take(20).ToListAsync(ct));

        if (openAttemptIds.Count == 0) return false;

        // One-time trial (8 Dec 2026): an attempt the trial holds keeps its own paper open in the same way.
        if (freeTrial is not null && await freeTrial.HasFundedAttemptOnContentAsync(userId, paper.Id, ct)) return true;

        var readingPrefix = FreePracticeKeys.ReadingPrefix(userId, paper.Id);
        return await db.FreePracticeUsages.AsNoTracking().AnyAsync(u =>
            u.UserId == userId
            && u.FundingSource == FreePracticeFunding.Promo
            && u.Outcome == FreePracticeOutcomes.Committed
            && (openAttemptIds.Contains(u.AttemptKey) || u.AttemptKey.StartsWith(readingPrefix)), ct);
    }

    private async Task<ContentEntitlementResult> AllowPaidAccessAsync(
        string? userId, ContentPaper paper, CancellationToken ct)
    {
        if (paper is null) throw new ArgumentNullException(nameof(paper));

        // 1. Paper-level free preview / free sample.
        if (HasTag(paper.TagsCsv, AccessFreeTag) || HasTag(paper.TagsCsv, FreeSampleTag))
        {
            return new ContentEntitlementResult(
                Allowed: true, Reason: "free_paper",
                CurrentTier: "free", RequiredScope: null);
        }

        // 2. Anonymous / no userId — only free papers visible.
        if (string.IsNullOrWhiteSpace(userId))
        {
            return new ContentEntitlementResult(
                Allowed: false, Reason: "no_active_subscription",
                CurrentTier: null,
                RequiredScope: $"subtest:{paper.SubtestCode}");
        }

        // 3. Paid mock attempt in flight. A mock credit was already consumed
        //    when the attempt started, so the attempt itself grants access to
        //    every paper bundled into it — otherwise a learner who bought a
        //    mock pack (but no content plan) would be debited and then hit a
        //    "Subscription required" wall on the first section.
        var mockAttemptGrants = await db.MockSectionAttempts.AsNoTracking()
            .Join(db.MockAttempts.AsNoTracking(),
                section => section.MockAttemptId,
                attempt => attempt.Id,
                (section, attempt) => new { section, attempt })
            .AnyAsync(x =>
                x.attempt.UserId == userId
                && x.section.ContentPaperId == paper.Id
                && x.attempt.State != AttemptState.Abandoned
                && x.attempt.State != AttemptState.Completed,
                ct);
        if (mockAttemptGrants)
        {
            return new ContentEntitlementResult(
                Allowed: true, Reason: "mock_attempt_grants",
                CurrentTier: "mock", RequiredScope: null);
        }

        var entitlement = await entitlementResolver.ResolveAsync(userId, ct);
        if (!entitlement.HasEligibleSubscription)
        {
            if (entitlement.SubscriptionStatus == SubscriptionStatus.Frozen)
            {
                return new ContentEntitlementResult(
                    Allowed: false, Reason: "subscription_frozen",
                    CurrentTier: "frozen",
                    RequiredScope: $"subtest:{paper.SubtestCode}");
            }
            if (entitlement.ExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow)
            {
                return new ContentEntitlementResult(
                    Allowed: false, Reason: "subscription_expired",
                    CurrentTier: "expired",
                    RequiredScope: $"subtest:{paper.SubtestCode}");
            }

            // Standalone AI packages (e.g. Reading Pro pkg_reading_pro) have
            // HasEligibleSubscription == false because they use the
            // "standalone-addon" planId. They still own live AiPackageCreditLots
            // with ReadingTestsRemaining / UnlimitedReading / SharedCredits.
            // Grant paper access when such a lot can fund the subtest — the
            // per-paper debit (DeductObjectivePracticeAsync) remains the
            // authoritative idempotent spend.
            if (aiPackageCreditService is not null
                && (string.Equals(paper.SubtestCode, "reading", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(paper.SubtestCode, "listening", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    if (await aiPackageCreditService.HasObjectivePracticeAllowanceAsync(userId, paper.SubtestCode, ct))
                    {
                        return new ContentEntitlementResult(
                            Allowed: true, Reason: "ai_package_grants_subtest",
                            CurrentTier: "ai_package", RequiredScope: null);
                    }
                }
                catch
                {
                    // Fall through to no_active_subscription — never crash the
                    // entitlement gate because the credit service threw.
                }
            }

            return new ContentEntitlementResult(
                Allowed: false, Reason: "no_active_subscription",
                CurrentTier: "free",
                RequiredScope: $"subtest:{paper.SubtestCode}");
        }

        var planShape = await ResolveContentPlanShapeAsync(entitlement, ct);
        if (planShape.AnchorBroken)
        {
            return new ContentEntitlementResult(
                Allowed: false,
                Reason: "plan_does_not_grant",
                CurrentTier: entitlement.Tier,
                RequiredScope: $"subtest:{paper.SubtestCode}");
        }

        var bundle = ParseBundle(planShape.EntitlementsJson, planShape.IncludedSubtestsJson);
        var currentTier = entitlement.IsTrial ? "trial" : bundle.Tier;

        if (string.Equals(bundle.Tier, "premium", StringComparison.OrdinalIgnoreCase))
        {
            return new ContentEntitlementResult(
                Allowed: true, Reason: "plan_grants_tier",
                CurrentTier: currentTier, RequiredScope: null);
        }

        if (bundle.GrantedPaperIds.Contains(paper.Id))
        {
            return new ContentEntitlementResult(
                Allowed: true, Reason: "plan_grants_paper",
                CurrentTier: currentTier, RequiredScope: null);
        }

        if (bundle.GrantedSubtests.Contains(paper.SubtestCode.ToLowerInvariant()))
        {
            return new ContentEntitlementResult(
                Allowed: true, Reason: "plan_grants_subtest",
                CurrentTier: currentTier, RequiredScope: null);
        }

        return new ContentEntitlementResult(
            Allowed: false, Reason: "plan_does_not_grant",
            CurrentTier: currentTier,
            RequiredScope: $"subtest:{paper.SubtestCode}");
    }

    public async Task RequireAccessAsync(string? userId, ContentPaper paper, CancellationToken ct, string? mode = null)
    {
        var result = await AllowAccessAsync(userId, paper, ct, mode);
        if (result.Allowed) return;

        // A covered account with no free attempt left and no paid access gets the free-limit answer, not the paywall.
        if (string.Equals(result.Reason, FreePracticeLimitReason, StringComparison.Ordinal)
            && freePractice is not null
            && !string.IsNullOrWhiteSpace(userId))
        {
            var limit = await freePractice.GetAvailabilityAsync(userId, paper.SubtestCode, GateMode(paper, mode), paper.Id, ct);
            if (limit.CoolingDown)
            {
                throw FreePracticeLimit.Create(limit);
            }
        }

        var msg = result.Reason switch
        {
            "subscription_frozen" =>
                "Your subscription is frozen. Resume access before attempting this paper.",
            "subscription_expired" =>
                "Your subscription has expired. Renew access before attempting this paper.",
            "no_active_subscription" =>
                "An active subscription is required to attempt this paper. Subscribe to a plan that includes this content.",
            _ =>
                $"Your current plan does not include this {paper.SubtestCode} paper. Upgrade or add this content pack to continue.",
        };

        if (result.Reason is "subscription_frozen" or "subscription_expired")
        {
            throw ApiException.Forbidden(result.Reason, msg);
        }

        throw ApiException.PaymentRequired("content_locked", msg);
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static bool HasTag(string? tagsCsv, string tag)
    {
        if (string.IsNullOrWhiteSpace(tagsCsv)) return false;
        foreach (var part in tagsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(part, tag, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Parses the plan's EntitlementsJson + IncludedSubtestsJson into a
    /// strongly-typed projection. Tolerates legacy plans (no "content" key) by
    /// falling back to IncludedSubtestsJson and a default tier of "premium"; any
    /// active paid subscription is assumed to grant general access until an admin
    /// chooses to scope it down via the new schema. Once a "content" object is
    /// present, it owns scoped access and legacy IncludedSubtestsJson is ignored.</summary>
    public static ContentEntitlementBundle ParseBundle(string? entitlementsJson, string? includedSubtestsJson)
    {
        string tier = "premium"; // legacy plans grant premium by default
        var subtests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var papers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        JsonElement? contentNode = null;

        if (!string.IsNullOrWhiteSpace(entitlementsJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(entitlementsJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("content", out var content)
                    && content.ValueKind == JsonValueKind.Object)
                {
                    contentNode = content.Clone();
                }
            }
            catch (JsonException) { /* tolerate malformed JSON; treat as legacy */ }
        }

        if (contentNode is not null)
        {
            tier = "free";
            var content = contentNode.Value;
            if (content.TryGetProperty("tier", out var t) && t.ValueKind == JsonValueKind.String)
            {
                var raw = t.GetString();
                if (!string.IsNullOrWhiteSpace(raw)) tier = raw.Trim().ToLowerInvariant();
            }
            if (content.TryGetProperty("subtests", out var st) && st.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in st.EnumerateArray())
                    if (el.ValueKind == JsonValueKind.String)
                        subtests.Add((el.GetString() ?? string.Empty).Trim().ToLowerInvariant());
            }
            if (content.TryGetProperty("papers", out var pp) && pp.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in pp.EnumerateArray())
                    if (el.ValueKind == JsonValueKind.String)
                        papers.Add((el.GetString() ?? string.Empty).Trim());
            }

            return new ContentEntitlementBundle(tier, subtests, papers);
        }

        // includedSubtestsJson is the legacy ["writing","speaking"] array.
        if (!string.IsNullOrWhiteSpace(includedSubtestsJson))
        {
            try
            {
                var arr = JsonSerializer.Deserialize<List<string>>(includedSubtestsJson) ?? [];
                foreach (var s in arr) if (!string.IsNullOrWhiteSpace(s)) subtests.Add(s.Trim().ToLowerInvariant());
            }
            catch (JsonException) { /* tolerate */ }
        }

        return new ContentEntitlementBundle(tier, subtests, papers);
    }

    private async Task<ContentPlanShape> ResolveContentPlanShapeAsync(EffectiveEntitlementSnapshot entitlement, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(entitlement.PlanVersionId))
        {
            var version = await db.BillingPlanVersions.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == entitlement.PlanVersionId, ct);
            if (version is null || !MatchesSubscriptionPlan(version, entitlement.PlanId, entitlement.PlanCode))
            {
                return new ContentPlanShape(null, null, AnchorBroken: true);
            }

            return new ContentPlanShape(version.EntitlementsJson, version.IncludedSubtestsJson, AnchorBroken: false);
        }

        var lookup = entitlement.PlanId ?? entitlement.PlanCode;
        if (string.IsNullOrWhiteSpace(lookup))
        {
            return new ContentPlanShape(null, null, AnchorBroken: true);
        }

        var normalizedPlan = lookup.Trim().ToLowerInvariant();
        var plan = await db.BillingPlans.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id.ToLower() == normalizedPlan || item.Code.ToLower() == normalizedPlan, ct);

        return plan is null
            ? new ContentPlanShape(null, null, AnchorBroken: true)
            : new ContentPlanShape(plan.EntitlementsJson, plan.IncludedSubtestsJson, AnchorBroken: false);
    }

    private static bool MatchesSubscriptionPlan(BillingPlanVersion version, string? planId, string? planCode)
        => (!string.IsNullOrWhiteSpace(planId)
                && (string.Equals(version.PlanId, planId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(version.Code, planId, StringComparison.OrdinalIgnoreCase)))
            || (!string.IsNullOrWhiteSpace(planCode)
                && string.Equals(version.Code, planCode, StringComparison.OrdinalIgnoreCase));

    private sealed record ContentPlanShape(string? EntitlementsJson, string? IncludedSubtestsJson, bool AnchorBroken);
}

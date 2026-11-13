using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Copies the bundled-grant fields from a <see cref="BillingPlan"/> (or
/// matching <see cref="BillingPlanVersion"/>) onto a new
/// <see cref="Subscription"/>.
///
/// <para>Used at subscription activation so the buyer immediately gets the
/// promised assessments / sessions / AI credits / Tutor Book unlock from the
/// purchased SKU (see the OET 2026 catalog — Mega Special bundles 5
/// assessments + 1 session, Nursing Premium bundles 5 + 5 AI + Basic
/// English, etc.).</para>
///
/// <para>Side-effect free — only mutates the passed Subscription. Callers
/// own persisting via <c>SaveChangesAsync</c>.</para>
/// </summary>
public static class SubscriptionBundleInitializer
{
    /// <summary>Apply the bundled grants from a <see cref="BillingPlan"/>
    /// to a freshly-created Subscription. Also stamps <c>ExpiresAt</c>
    /// from <c>AccessDurationDays</c>.</summary>
    public static void ApplyBundle(Subscription subscription, BillingPlan plan, DateTimeOffset now)
    {
        subscription.WritingAssessmentsRemaining = ResolveWritingAssessments(plan.BundledWritingAssessments, plan.Code);
        subscription.SpeakingSessionsRemaining = plan.BundledSpeakingSessions;
        subscription.AiCreditsRemaining = plan.BundledAiCredits;
        subscription.TutorBookUnlocked = plan.BundledTutorBook;
        subscription.BasicEnglishUnlocked = ResolveBasicEnglish(plan.BundledBasicEnglish, plan.Code);
        subscription.AccessDurationDays = ResolveAccessDurationDays(plan.AccessDurationDays, plan.Code);
        subscription.ExpiresAt = ResolveExpiry(subscription, now, plan.AccessDurationDays, plan.Code);
    }

    /// <summary>Same as <see cref="ApplyBundle(Subscription, BillingPlan, DateTimeOffset)"/>
    /// but reads from an immutable <see cref="BillingPlanVersion"/> snapshot — preferred
    /// at activation time so the bundle is locked to the purchased version even if
    /// the live plan is later edited.</summary>
    public static void ApplyBundle(Subscription subscription, BillingPlanVersion version, DateTimeOffset now)
    {
        subscription.WritingAssessmentsRemaining = ResolveWritingAssessments(version.BundledWritingAssessments, version.Code);
        subscription.SpeakingSessionsRemaining = version.BundledSpeakingSessions;
        subscription.AiCreditsRemaining = version.BundledAiCredits;
        subscription.TutorBookUnlocked = version.BundledTutorBook;
        subscription.BasicEnglishUnlocked = ResolveBasicEnglish(version.BundledBasicEnglish, version.Code);
        subscription.AccessDurationDays = ResolveAccessDurationDays(version.AccessDurationDays, version.Code);
        subscription.ExpiresAt = ResolveExpiry(subscription, now, version.AccessDurationDays, version.Code);
    }

    /// <summary>
    /// Apply ONLY the non-AI bundled entitlements from a <see cref="BillingPlan"/>
    /// to a Subscription (writing assessments, speaking sessions, Tutor Book,
    /// Basic English, and the access-duration expiry).
    ///
    /// <para>Deliberately does NOT touch <c>AiCreditsRemaining</c>. AI credits are
    /// granted exactly once at fulfillment via the AI-credit ledger
    /// (<c>CreditAiLedgerForPlanPaymentAsync</c>) under its own idempotency guard;
    /// this method is called alongside that flow, so it must leave AI credits as
    /// the single source of truth to avoid double-counting.</para>
    ///
    /// <para>Use this from webhook fulfillment where the plan's AI credits are
    /// handled separately. Use <see cref="ApplyBundle(Subscription, BillingPlan, DateTimeOffset)"/>
    /// instead when you want the complete bundle (including AI credits) applied
    /// in one shot at first activation.</para>
    /// </summary>
    public static void ApplyPlanEntitlements(Subscription subscription, BillingPlan plan, DateTimeOffset now)
    {
        subscription.WritingAssessmentsRemaining = ResolveWritingAssessments(plan.BundledWritingAssessments, plan.Code);
        subscription.SpeakingSessionsRemaining = plan.BundledSpeakingSessions;
        subscription.TutorBookUnlocked = plan.BundledTutorBook;
        subscription.BasicEnglishUnlocked = ResolveBasicEnglish(plan.BundledBasicEnglish, plan.Code);
        subscription.AccessDurationDays = ResolveAccessDurationDays(plan.AccessDurationDays, plan.Code);
        subscription.ExpiresAt = ResolveExpiry(subscription, now, plan.AccessDurationDays, plan.Code);
    }

    /// <summary>Immutable-snapshot flavour of
    /// <see cref="ApplyPlanEntitlements(Subscription, BillingPlan, DateTimeOffset)"/>
    /// — reads the bundled entitlements from a locked <see cref="BillingPlanVersion"/>
    /// so the grant matches the purchased version even if the live plan was later
    /// edited. Does NOT touch <c>AiCreditsRemaining</c> (see remarks on the
    /// <see cref="BillingPlan"/> overload).</summary>
    public static void ApplyPlanEntitlements(Subscription subscription, BillingPlanVersion version, DateTimeOffset now)
    {
        subscription.WritingAssessmentsRemaining = ResolveWritingAssessments(version.BundledWritingAssessments, version.Code);
        subscription.SpeakingSessionsRemaining = version.BundledSpeakingSessions;
        subscription.TutorBookUnlocked = version.BundledTutorBook;
        subscription.BasicEnglishUnlocked = ResolveBasicEnglish(version.BundledBasicEnglish, version.Code);
        subscription.AccessDurationDays = ResolveAccessDurationDays(version.AccessDurationDays, version.Code);
        subscription.ExpiresAt = ResolveExpiry(subscription, now, version.AccessDurationDays, version.Code);
    }

    /// <summary>
    /// Apply ONLY the non-AI add-on entitlements to a Subscription: increment
    /// writing assessments by <c>LettersGranted</c> and speaking sessions by
    /// <c>SessionsGranted</c>. Tutor Book products are manual WhatsApp delivery
    /// and intentionally grant no platform entitlement.
    ///
    /// <para>Deliberately does NOT touch <c>AiCreditsRemaining</c>. AI-credit
    /// add-ons are granted separately via the AI-credit ledger
    /// (<c>CreditAiLedgerForAddOnPaymentAsync</c>) under its own idempotency
    /// guard; this method runs alongside that flow, so it must leave AI credits
    /// alone to avoid double-counting.</para>
    ///
    /// <para>Idempotent only when the caller wraps it in a once-per-grant window
    /// (e.g. the <c>existingItem is null</c> branch in webhook fulfillment) — this
    /// helper does not inspect history.</para>
    /// </summary>
    public static void ApplyAddOnEntitlements(Subscription subscription, BillingAddOn addon)
        => ApplyAddOnEntitlements(subscription, addon, 1);

    /// <summary>Same, for <paramref name="quantity"/> purchased units (a cart may buy the same add-on several times).</summary>
    public static void ApplyAddOnEntitlements(Subscription subscription, BillingAddOn addon, int quantity)
    {
        quantity = Math.Max(1, quantity);
        if (addon.LettersGranted > 0)
        {
            subscription.WritingAssessmentsRemaining = checked(subscription.WritingAssessmentsRemaining + addon.LettersGranted * quantity);
        }
        if (addon.SessionsGranted > 0)
        {
            subscription.SpeakingSessionsRemaining = checked(subscription.SpeakingSessionsRemaining + addon.SessionsGranted * quantity);
        }
    }

    /// <summary>Immutable-snapshot flavour of
    /// <see cref="ApplyAddOnEntitlements(Subscription, BillingAddOn)"/> — reads
    /// <c>LettersGranted</c> / <c>SessionsGranted</c> / <c>AddonKind</c> from a
    /// locked <see cref="BillingAddOnVersion"/>. Does NOT touch
    /// <c>AiCreditsRemaining</c>.</summary>
    public static void ApplyAddOnEntitlements(Subscription subscription, BillingAddOnVersion version)
        => ApplyAddOnEntitlements(subscription, version, 1);

    /// <summary>Same, for <paramref name="quantity"/> purchased units.</summary>
    public static void ApplyAddOnEntitlements(Subscription subscription, BillingAddOnVersion version, int quantity)
    {
        quantity = Math.Max(1, quantity);
        if (version.LettersGranted > 0)
        {
            subscription.WritingAssessmentsRemaining = checked(subscription.WritingAssessmentsRemaining + version.LettersGranted * quantity);
        }
        if (version.SessionsGranted > 0)
        {
            subscription.SpeakingSessionsRemaining = checked(subscription.SpeakingSessionsRemaining + version.SessionsGranted * quantity);
        }
    }

    /// <summary>Apply an add-on grant to an existing Subscription. Increments
    /// the matching counter or flips the matching flag. Idempotent only when
    /// caller wraps in their own idempotency window — this helper does not
    /// inspect history.</summary>
    public static void ApplyAddOnGrant(Subscription subscription, BillingAddOn addon)
        => ApplyAddOnGrant(subscription, addon, 1);

    /// <summary>Apply an add-on grant for the requested number of purchased units.</summary>
    public static void ApplyAddOnGrant(Subscription subscription, BillingAddOn addon, int quantity)
    {
        quantity = Math.Max(1, quantity);
        if (addon.LettersGranted > 0)
        {
            subscription.WritingAssessmentsRemaining = checked(subscription.WritingAssessmentsRemaining + addon.LettersGranted * quantity);
        }
        if (addon.SessionsGranted > 0)
        {
            subscription.SpeakingSessionsRemaining = checked(subscription.SpeakingSessionsRemaining + addon.SessionsGranted * quantity);
        }
        if (addon.GrantCredits > 0)
        {
            subscription.AiCreditsRemaining = checked(subscription.AiCreditsRemaining + addon.GrantCredits * quantity);
        }
    }

    /// <summary>Add-on version flavour for use inside webhook handlers where
    /// the immutable snapshot is preferred over the live add-on row.</summary>
    public static void ApplyAddOnGrant(Subscription subscription, BillingAddOnVersion version)
    {
        if (version.LettersGranted > 0)
        {
            subscription.WritingAssessmentsRemaining = checked(subscription.WritingAssessmentsRemaining + version.LettersGranted);
        }
        if (version.SessionsGranted > 0)
        {
            subscription.SpeakingSessionsRemaining = checked(subscription.SpeakingSessionsRemaining + version.SessionsGranted);
        }
        if (version.GrantCredits > 0)
        {
            subscription.AiCreditsRemaining = checked(subscription.AiCreditsRemaining + version.GrantCredits);
        }
    }

    /// <summary>Reverse a grant (refund / chargeback). Counters clamp at zero.</summary>
    public static void ReverseAddOnGrant(Subscription subscription, BillingAddOnVersion version)
    {
        if (version.LettersGranted > 0)
        {
            subscription.WritingAssessmentsRemaining = Math.Max(0, subscription.WritingAssessmentsRemaining - version.LettersGranted);
        }
        if (version.SessionsGranted > 0)
        {
            subscription.SpeakingSessionsRemaining = Math.Max(0, subscription.SpeakingSessionsRemaining - version.SessionsGranted);
        }
        if (version.GrantCredits > 0)
        {
            subscription.AiCreditsRemaining = Math.Max(0, subscription.AiCreditsRemaining - version.GrantCredits);
        }
        // tutor_book is intentionally not auto-revoked on refund — leave that to admin action.
    }

    /// <summary>Hard ceiling on the automatic web access granted through the billing/
    /// fulfilment pipeline (checkout completion, manual-payment approval feeding into
    /// admin "Mark Fulfilled", and admin package grants) — 6 months, with NO exception
    /// for any profession or any package. A plan configured with a longer
    /// <c>AccessDurationDays</c> (including the legacy 0/negative "no expiry" and
    /// &gt;=9999 "permanent" sentinels — there is no permanent automatic grant any
    /// more) is silently clamped down to this ceiling rather than honoured.
    /// Owner directive, 2026-08-31: "Automatic Access on website after clicking Mark
    /// Fulfilled must be only for 6 months not more than that ... for any profession
    /// or for any package." The single exception, by plan code, is the Ultimate OET Course
    /// (owner brief 15 Oct 2026): 12 calendar months, see <see cref="UltimateCoursePolicy"/>.</summary>
    internal const int MaxAccessDurationDays = 180;

    // Owner brief 28 Oct 2026: an Ultimate plan carries 5 personal Writing letters (was 3), by plan code, so a purchase
    // pinned to a plan version minted before the change still gets all five. Every other plan keeps its stored count.
    private static int ResolveWritingAssessments(int bundledWritingAssessments, string? planCode)
        => UltimateCoursePolicy.IsUltimatePlanCode(planCode)
            ? Math.Max(bundledWritingAssessments, UltimateCoursePolicy.PersonalLetters)
            : bundledWritingAssessments;

    // Owner order 21 Oct 2026: every Ultimate plan gifts the Basic English Course by plan code, even when the plan
    // version the buyer is pinned to (a pending purchase made before the gift) still carries the old bundle flag.
    private static bool ResolveBasicEnglish(bool bundledBasicEnglish, string? planCode)
        => bundledBasicEnglish || UltimateCoursePolicy.GrantsBasicEnglish(planCode);

    // Owner brief 15 Oct 2026 (Ultimate OET Course): the ONE package family allowed past the 180-day ceiling,
    // by plan code, for 12 calendar months. Every other package keeps the ceiling exactly as before.
    private static int ResolveAccessDurationDays(int accessDurationDays, string? planCode = null)
        => UltimateCoursePolicy.IsUltimatePlanCode(planCode)
            ? UltimateCoursePolicy.AccessDays
            : accessDurationDays <= 0 ? MaxAccessDurationDays : Math.Min(accessDurationDays, MaxAccessDurationDays);

    private static DateTimeOffset? ResolveExpiry(
        Subscription subscription, DateTimeOffset now, int accessDurationDays, string? planCode = null)
    {
        // Idempotent initial-grant expiry: anchor on StartedAt (the purchase
        // instant), NOT on the current ExpiresAt. The previous anchor-on-future
        // implementation was additive — calling ApplyBundle/ApplyPlanEntitlements
        // twice (checkout completion + manual approval, or a webhook replay that
        // re-entered the grant) pushed ExpiresAt out by 2× capped days
        // (≈360 days observed 02/09/2026 → 28/08/2027). Anchoring on StartedAt
        // makes repeats converge on the same cutoff. Genuine extensions must use
        // the explicit ExtendSubscription path, never re-applying the bundle.
        var cappedDays = ResolveAccessDurationDays(accessDurationDays, planCode);
        var anchor = subscription.StartedAt == default ? now : subscription.StartedAt;
        // If StartedAt lies in the future (pre-provisioned), anchor on now so
        // access still starts when the grant runs rather than in the future.
        if (anchor > now) anchor = now;
        // "Activate 12 calendar months from purchase" (Ultimate brief): calendar months, not 365 days.
        return UltimateCoursePolicy.IsUltimatePlanCode(planCode)
            ? anchor.AddMonths(UltimateCoursePolicy.AccessMonths)
            : anchor.AddDays(cappedDays);
    }
}

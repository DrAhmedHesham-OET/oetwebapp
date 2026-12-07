using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Assessment;
using OetLearner.Api.Services.Reading;

namespace OetLearner.Api.Services;

public partial class LearnerService
{

    private sealed record ExperimentVariant(string Code, int Weight, decimal PriceMultiplier);

    /// <summary>
    /// Looks up any running pricing experiment for the given product, deterministically
    /// assigns the user to a variant via SHA-256 hash, persists the assignment, and
    /// returns the assignment id and priceMultiplier. Returns (null, 1.0) if no
    /// experiment applies or the user falls outside the rollout bucket.
    /// </summary>
    private async Task<(string? AssignmentId, decimal Multiplier)> TryApplyPricingExperimentAsync(
        string userId, string targetType, string targetId, CancellationToken ct)
    {
        var userRegion = await db.AccountsForUser(userId)
            .Select(u => u.PreferredRegion)
            .FirstOrDefaultAsync(ct);

        var experiments = await db.PricingExperiments
            .Where(e => e.Status == "running"
                && e.TargetType == targetType
                && e.TargetId == targetId
                && (e.Region == "*" || e.Region == userRegion))
            .ToListAsync(ct);

        foreach (var experiment in experiments)
        {
            // Deterministic rollout check: SHA-256(experimentId:userId) → bucket mod 100
            var rolloutHash = SHA256.HashData(Encoding.UTF8.GetBytes($"{experiment.Id}:{userId}"));
            var rolloutBucket = (int)(BinaryPrimitives.ReadUInt64BigEndian(rolloutHash) % 100);
            if (rolloutBucket >= experiment.RolloutPercent)
                continue;

            var variants = JsonSupport.Deserialize<List<ExperimentVariant>>(experiment.VariantsJson, []);
            if (variants.Count == 0)
                continue;

            // Deterministic variant pick: SHA-256(experimentId:userId:variant) → weighted selection
            var variantHash = SHA256.HashData(Encoding.UTF8.GetBytes($"{experiment.Id}:{userId}:variant"));
            var totalWeight = variants.Sum(v => v.Weight);
            if (totalWeight <= 0)
                continue;
            var variantBucket = (int)(BinaryPrimitives.ReadUInt64BigEndian(variantHash) % (ulong)totalWeight);
            string assignedCode = variants[^1].Code;
            int cumulative = 0;
            foreach (var v in variants)
            {
                cumulative += v.Weight;
                if (variantBucket < cumulative) { assignedCode = v.Code; break; }
            }

            // Upsert assignment (unique index on ExperimentId + UserId prevents duplicates)
            var existing = await db.PricingExperimentAssignments
                .FirstOrDefaultAsync(a => a.ExperimentId == experiment.Id && a.UserId == userId, ct);

            if (existing is not null)
            {
                // Respect the pre-existing assignment — don't re-randomise on re-quote
                var existingVariant = variants.FirstOrDefault(v => v.Code == existing.VariantCode);
                return (existing.Id, existingVariant?.PriceMultiplier ?? 1m);
            }

            var assignmentId = TruncateIdentifier($"pea-{Guid.NewGuid():N}");
            db.PricingExperimentAssignments.Add(new PricingExperimentAssignment
            {
                Id = assignmentId,
                ExperimentId = experiment.Id,
                UserId = userId,
                VariantCode = assignedCode,
                AssignedAt = DateTimeOffset.UtcNow,
            });

            var multiplier = variants.FirstOrDefault(v => v.Code == assignedCode)?.PriceMultiplier ?? 1m;
            return (assignmentId, multiplier);
        }

        return (null, 1m);
    }

    private async Task<BillingPlan?> FindBillingPlanAsync(string planCode, CancellationToken cancellationToken)
    {
        var normalized = NormalizeBillingCode(planCode);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return await db.BillingPlans.AsNoTracking()
            .FirstOrDefaultAsync(plan => plan.Code.ToLower() == normalized
                || plan.Id.ToLower() == normalized, cancellationToken);
    }

    private async Task<BillingAddOn?> FindBillingAddOnAsync(string addOnCode, CancellationToken cancellationToken)
    {
        var normalized = NormalizeBillingCode(addOnCode);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return await db.BillingAddOns.AsNoTracking()
            .FirstOrDefaultAsync(addOn => addOn.Code.ToLower() == normalized
                || addOn.Id.ToLower() == normalized, cancellationToken);
    }

    private async Task<bool> IsAiPackageAddOnAsync(string addOnCode, CancellationToken cancellationToken)
    {
        var addOn = await FindBillingAddOnAsync(addOnCode, cancellationToken);
        return string.Equals(addOn?.AddonKind, "ai_package", StringComparison.OrdinalIgnoreCase);
    }

      private async Task<BillingCoupon?> FindBillingCouponAsync(string couponCode, CancellationToken cancellationToken)
      {
          var normalized = NormalizeBillingCode(couponCode);
          if (string.IsNullOrWhiteSpace(normalized))
          {
            return null;
        }

          return await db.BillingCoupons.AsNoTracking()
              .FirstOrDefaultAsync(coupon => coupon.Code.ToLower() == normalized
                  || coupon.Id.ToLower() == normalized, cancellationToken);
      }

      private async Task<BillingPlan?> FindPurchasableBillingPlanAsync(string planCode, CancellationToken cancellationToken)
      {
          var plan = await FindBillingPlanAsync(planCode, cancellationToken);
          return plan is not null && plan.Status == BillingPlanStatus.Active && plan.IsVisible && !plan.IsDraft
              ? plan
              : null;
      }

      /// <summary>
      /// Gate a plan purchase on the buyer's registered profession. A plan tagged
      /// <c>all</c> (or untagged) is sold to everyone; anything else must match the
      /// buyer's ActiveProfessionId, because the package's content is resolved on the
      /// subtest x profession axis and a mismatched buyer would pay for an empty course.
      /// Runs on every checkout entry point (fresh quote and saved quote) so a profession
      /// changed after the quote was built cannot slip through.
      /// </summary>
      private async Task EnsurePlanMatchesLearnerProfessionAsync(
          LearnerUser user,
          BillingPlan plan,
          CancellationToken cancellationToken)
      {
          // Final Master brief (30 Oct 2026): Nursing is never sold Ultimate, the GBP 140 / 165 bundles or ANY Full Crash tier, even
          // through a direct link or a quote made before the change. The independent Writing / Speaking Crash products are untouched.
          if (OetLearner.Api.Services.Entitlements.CourseBundlePolicy.IsBlockedForCategory(
                  plan.Code, OetLearner.Api.Services.Entitlements.CourseCategoryResolver.Resolve(user.ActiveProfessionId)))
          {
              throw ApiException.Validation(
                  "plan_not_offered_for_nursing",
                  $"{plan.Name} is not offered to Nursing candidates. Choose the Classic Nursing OET Course or the Nursing Premium Bundle.",
                  [new ApiFieldError("priceId", "plan_not_offered_for_nursing", "Choose a package that is offered for your profession.")]);
          }

          var planProfession = plan.Profession?.Trim();
          if (string.IsNullOrWhiteSpace(planProfession)
              || string.Equals(planProfession, "all", StringComparison.OrdinalIgnoreCase))
          {
              return;
          }

          // The Modified Allied Health umbrella plan also accepts every allied discipline (the actual profession stays on the account).
          if (!OetLearner.Api.Services.Entitlements.AlliedUmbrellaPolicy.LearnerMatchesPlan(planProfession, user.ActiveProfessionId))
          {
              throw ApiException.Validation(
                  "profession_mismatch",
                  $"{plan.Name} is only available to learners registered under a different profession.",
                  [new ApiFieldError("priceId", "profession_mismatch", "Choose a package that matches your registered profession.")]);
          }

          // A package whose enabled content modules resolve to zero items for this
          // profession is unsellable — block it here rather than let the learner pay for
          // an empty course (e.g. Physiotherapy packages while no physiotherapy video
          // exists yet). Fails open when the service is unregistered.
          if (planContentAvailability is null)
          {
              return;
          }

          var availability = await planContentAvailability.ResolveAsync(plan, user.ActiveProfessionId, cancellationToken);
          if (availability.EmptyEnabledModules.Count > 0)
          {
              throw ApiException.Validation(
                  "content_unavailable_for_profession",
                  $"{plan.Name} has no {string.Join(", ", availability.EmptyEnabledModules)} content for your profession yet. Please contact support.",
                  [new ApiFieldError("priceId", "content_unavailable", "Choose a package that has content for your profession.")]);
          }
      }

      private async Task<bool> UserOwnsTutorBookAsync(string userId, CancellationToken cancellationToken)
          => await db.Subscriptions.AsNoTracking().AnyAsync(s =>
              s.UserId == userId
              && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial)
              && s.TutorBookUnlocked, cancellationToken);

      /// <summary>
      /// Full Course / Crash bundles (owner brief 28 Oct 2026, docs/FULL-CRASH-BUNDLES-2026-10-29.md section 4). Refuses, with an
      /// explained entitlement restriction, a bundle the learner already holds, a lower tier than one they hold, and a plain
      /// purchase of a higher tier while a lower one is live (that is an upgrade and must pay only the difference). Returns the
      /// live plan row of the lower tier being upgraded, or null when nothing in the same family and category is held. Only
      /// current, unexpired subscriptions count: a lapsed bundle can be bought again at the full price.
      /// </summary>
      private async Task<BillingPlan?> ResolveBundleUpgradeReferenceAsync(
          string userId,
          BillingPlan targetPlan,
          string normalizedProductType,
          CancellationToken cancellationToken)
      {
          var family = OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Family(targetPlan.Code);
          var classicFrom = OetLearner.Api.Services.Entitlements.CourseBundlePolicy.ClassicUpgradeSourceCode(targetPlan.Code);
          if (family is null && classicFrom is null)
          {
              return null;
          }

          var category = OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Category(targetPlan.Code);
          var targetTier = OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Tier(targetPlan.Code);
          var now = DateTimeOffset.UtcNow;
          var heldCodes = await db.Subscriptions.AsNoTracking()
              .Where(s => s.UserId == userId
                  && s.PlanId != Subscription.StandaloneAddonPlanId
                  && SubscriptionStateMachine.CurrentOwnershipStatuses.Contains(s.Status)
                  && (s.ExpiresAt == null || s.ExpiresAt > now))
              .Select(s => s.PlanId)
              .ToListAsync(cancellationToken);
          var sameChain = family is null
              ? new List<string>()
              : heldCodes
                  .Where(code => OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Family(code) == family
                      && OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Category(code) == category)
                  .ToList();
          if (sameChain.Count == 0)
          {
              // The Classic course this plan upgrades (Final Master brief): a current holder pays only the difference, whether
              // they arrive through Upgrade or the plan's own card, so the card never becomes a way to pay the full price twice.
              return classicFrom is not null
                  && heldCodes.Any(code => string.Equals(code, classicFrom, StringComparison.OrdinalIgnoreCase)
                      || string.Equals(code, $"plan_{classicFrom}", StringComparison.OrdinalIgnoreCase))
                  ? await FindBillingPlanAsync(classicFrom, cancellationToken)
                  : null;
          }

          if (sameChain.Any(code => OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Tier(code) == targetTier))
          {
              throw ApiException.Validation(
                  "bundle_already_owned",
                  $"You already have {targetPlan.Name}. It stays on your account; you can add Writing or Speaking assessments on our website or upgrade to a higher package.",
                  [new ApiFieldError("priceId", "already_owned", "Choose a higher package to upgrade, or add website practice instead.")]);
          }

          if (sameChain.Any(code => OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Tier(code) > targetTier))
          {
              throw ApiException.Validation(
                  "bundle_downgrade_not_allowed",
                  $"{targetPlan.Name} is a lower package than one you already hold, so it cannot be bought. Nothing on your account changes.",
                  [new ApiFieldError("priceId", "downgrade_not_allowed", "Choose a higher package to upgrade, or add website practice instead.")]);
          }

          if (!string.Equals(normalizedProductType, "plan_upgrade", StringComparison.Ordinal))
          {
              throw ApiException.Validation(
                  "bundle_upgrade_required",
                  $"You already hold a lower package in this course. Use Upgrade to pay only the difference for {targetPlan.Name}.",
                  [new ApiFieldError("priceId", "upgrade_required", "Use the Upgrade button on your current package.")]);
          }

          var held = sameChain.OrderByDescending(code => OetLearner.Api.Services.Entitlements.CourseBundlePolicy.Tier(code)).First();
          return await FindBillingPlanAsync(held, cancellationToken);
      }

      private async Task<BillingAddOn?> FindPurchasableBillingAddOnAsync(string addOnCode, CancellationToken cancellationToken)
      {
          var addOn = await FindBillingAddOnAsync(addOnCode, cancellationToken);
          return addOn is not null && addOn.Status == BillingAddOnStatus.Active
              ? addOn
              : null;
      }

      private static bool IsAddOnCompatibleWithPlan(BillingAddOn addOn, BillingPlan? plan, bool eligibilityCheckedByCaller = true)
      {
          var compatiblePlanCodes = JsonSupport.Deserialize<List<string>>(addOn.CompatiblePlanCodesJson, []);

          if (addOn.AppliesToAllPlans)
          {
              return true;
          }

          // No explicit plan list: nothing restricts the add-on here. An add-on that needs an eligible parent (Writing letters,
          // private Speaking, Tutor Book) is seeded with AppliesToAllPlans = false and an empty list because its eligibility
          // is decided by AddonEligibilityService / AddonEligibilityPolicy, which every quote runs first. Refusing the empty
          // list here made every such add-on fail checkout with "addon_incompatible" (the Ultimate refusal, 2 Nov 2026).
          // The review-credit-pack path runs no eligibility check, so it passes eligibilityCheckedByCaller = false and an add-on
          // that needs an eligible parent is still refused there (it must never be bought as a review pack).
          if (compatiblePlanCodes.Count == 0)
          {
              return eligibilityCheckedByCaller || !addOn.RequiresEligibleParent;
          }

          if (plan is null)
          {
              return false;
          }

          return compatiblePlanCodes.Any(code =>
              string.Equals(code, plan.Code, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(code, plan.Id, StringComparison.OrdinalIgnoreCase));
      }

      private async Task<BillingCatalogVersionRef?> ResolvePlanVersionRefAsync(BillingPlan plan, CancellationToken cancellationToken)
      {
          BillingPlanVersion? version = null;
          if (!string.IsNullOrWhiteSpace(plan.ActiveVersionId))
          {
              version = await db.BillingPlanVersions.AsNoTracking()
                  .FirstOrDefaultAsync(item => item.PlanId == plan.Id && item.Id == plan.ActiveVersionId, cancellationToken);
          }

          if (version is null && !string.IsNullOrWhiteSpace(plan.LatestVersionId))
          {
              version = await db.BillingPlanVersions.AsNoTracking()
                  .FirstOrDefaultAsync(item => item.PlanId == plan.Id && item.Id == plan.LatestVersionId, cancellationToken);
          }

          version ??= await db.BillingPlanVersions.AsNoTracking()
              .Where(item => item.PlanId == plan.Id)
              .OrderByDescending(item => item.VersionNumber)
              .FirstOrDefaultAsync(cancellationToken);

          return version is not null && BillingPlanMatchesVersion(plan, version)
              ? new BillingCatalogVersionRef(version.Id, version.VersionNumber)
              : null;
      }

      private async Task<BillingCatalogVersionRef?> ResolveAddOnVersionRefAsync(BillingAddOn addOn, CancellationToken cancellationToken)
      {
          BillingAddOnVersion? version = null;
          if (!string.IsNullOrWhiteSpace(addOn.ActiveVersionId))
          {
              version = await db.BillingAddOnVersions.AsNoTracking()
                  .FirstOrDefaultAsync(item => item.AddOnId == addOn.Id && item.Id == addOn.ActiveVersionId, cancellationToken);
          }

          if (version is null && !string.IsNullOrWhiteSpace(addOn.LatestVersionId))
          {
              version = await db.BillingAddOnVersions.AsNoTracking()
                  .FirstOrDefaultAsync(item => item.AddOnId == addOn.Id && item.Id == addOn.LatestVersionId, cancellationToken);
          }

          version ??= await db.BillingAddOnVersions.AsNoTracking()
              .Where(item => item.AddOnId == addOn.Id)
              .OrderByDescending(item => item.VersionNumber)
              .FirstOrDefaultAsync(cancellationToken);

          return version is not null && BillingAddOnMatchesVersion(addOn, version)
              ? new BillingCatalogVersionRef(version.Id, version.VersionNumber)
              : null;
      }

      private async Task<BillingCatalogVersionRef?> ResolveCouponVersionRefAsync(BillingCoupon coupon, CancellationToken cancellationToken)
      {
          BillingCouponVersion? version = null;
          if (!string.IsNullOrWhiteSpace(coupon.ActiveVersionId))
          {
              version = await db.BillingCouponVersions.AsNoTracking()
                  .FirstOrDefaultAsync(item => item.CouponId == coupon.Id && item.Id == coupon.ActiveVersionId, cancellationToken);
          }

          if (version is null && !string.IsNullOrWhiteSpace(coupon.LatestVersionId))
          {
              version = await db.BillingCouponVersions.AsNoTracking()
                  .FirstOrDefaultAsync(item => item.CouponId == coupon.Id && item.Id == coupon.LatestVersionId, cancellationToken);
          }

          version ??= await db.BillingCouponVersions.AsNoTracking()
              .Where(item => item.CouponId == coupon.Id)
              .OrderByDescending(item => item.VersionNumber)
              .FirstOrDefaultAsync(cancellationToken);

          return version is not null && BillingCouponMatchesVersion(coupon, version)
              ? new BillingCatalogVersionRef(version.Id, version.VersionNumber)
              : null;
      }

      private static bool BillingPlanMatchesVersion(BillingPlan plan, BillingPlanVersion version)
          // Name/Description are presentation copy mirrored from Subscriptions & Packages
          // without a catalog version, so they are not part of the commercial-terms gate.
          => string.Equals(plan.Code, version.Code, StringComparison.Ordinal)
             && plan.Price == version.Price
             && string.Equals(plan.Currency, version.Currency, StringComparison.Ordinal)
             && string.Equals(plan.Interval, version.Interval, StringComparison.Ordinal)
             && plan.DurationMonths == version.DurationMonths
             && plan.IsVisible == version.IsVisible
             && plan.IsRenewable == version.IsRenewable
             && plan.TrialDays == version.TrialDays
             && plan.DisplayOrder == version.DisplayOrder
             && plan.IncludedCredits == version.IncludedCredits
             && string.Equals(plan.IncludedSubtestsJson, version.IncludedSubtestsJson, StringComparison.Ordinal)
             && string.Equals(plan.EntitlementsJson, version.EntitlementsJson, StringComparison.Ordinal)
             && plan.Status == version.Status
             && plan.ArchivedAt == version.ArchivedAt;

      private static bool BillingAddOnMatchesVersion(BillingAddOn addOn, BillingAddOnVersion version)
          // Name/Description are mirrored presentation copy (see BillingPlanMatchesVersion).
          => string.Equals(addOn.Code, version.Code, StringComparison.Ordinal)
             && addOn.Price == version.Price
             && string.Equals(addOn.Currency, version.Currency, StringComparison.Ordinal)
             && string.Equals(addOn.Interval, version.Interval, StringComparison.Ordinal)
             && addOn.Status == version.Status
             && addOn.IsRecurring == version.IsRecurring
             && addOn.DurationDays == version.DurationDays
             && addOn.GrantCredits == version.GrantCredits
             && string.Equals(addOn.GrantEntitlementsJson, version.GrantEntitlementsJson, StringComparison.Ordinal)
             && string.Equals(addOn.CompatiblePlanCodesJson, version.CompatiblePlanCodesJson, StringComparison.Ordinal)
             && addOn.AppliesToAllPlans == version.AppliesToAllPlans
             && addOn.IsStackable == version.IsStackable
             && addOn.QuantityStep == version.QuantityStep
             && addOn.MaxQuantity == version.MaxQuantity
             && addOn.DisplayOrder == version.DisplayOrder;

      private static bool BillingCouponMatchesVersion(BillingCoupon coupon, BillingCouponVersion version)
          => string.Equals(coupon.Code, version.Code, StringComparison.Ordinal)
             && string.Equals(coupon.Name, version.Name, StringComparison.Ordinal)
             && string.Equals(coupon.Description, version.Description, StringComparison.Ordinal)
             && coupon.DiscountType == version.DiscountType
             && coupon.DiscountValue == version.DiscountValue
             && string.Equals(coupon.Currency, version.Currency, StringComparison.Ordinal)
             && coupon.Status == version.Status
             && coupon.StartsAt == version.StartsAt
             && coupon.EndsAt == version.EndsAt
             && coupon.UsageLimitTotal == version.UsageLimitTotal
             && coupon.UsageLimitPerUser == version.UsageLimitPerUser
             && coupon.MinimumSubtotal == version.MinimumSubtotal
             && string.Equals(coupon.ApplicablePlanCodesJson, version.ApplicablePlanCodesJson, StringComparison.Ordinal)
             && string.Equals(coupon.ApplicableAddOnCodesJson, version.ApplicableAddOnCodesJson, StringComparison.Ordinal)
             && coupon.IsStackable == version.IsStackable
             && string.Equals(coupon.Notes, version.Notes, StringComparison.Ordinal);

      private async Task<int> CountCouponRedemptionsAsync(BillingCoupon coupon, string? userId, CancellationToken cancellationToken)
      {
          var normalizedCouponCode = NormalizeBillingCode(coupon.Code);
          var query = db.BillingCouponRedemptions.Where(redemption =>
              redemption.Status != BillingRedemptionStatus.Voided
              && (redemption.CouponId == coupon.Id
                  || (redemption.CouponId == null && redemption.CouponCode.ToLower() == normalizedCouponCode)));

          if (!string.IsNullOrWhiteSpace(userId))
          {
              query = query.Where(redemption => redemption.UserId == userId);
          }

          return await query.CountAsync(cancellationToken);
      }

      private static Dictionary<string, string> DeserializeAddOnVersionIds(BillingQuote quote)
          => new(JsonSupport.Deserialize<Dictionary<string, string>>(quote.AddOnVersionIdsJson, new Dictionary<string, string>()), StringComparer.OrdinalIgnoreCase);

      private static string NormalizeBillingCode(string? value)
          => (value ?? string.Empty).Trim().ToLowerInvariant();

    private static List<string> NormalizeCodes(IEnumerable<string>? codes)
        => (codes ?? Array.Empty<string>()).Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Identity of a quote REQUEST (not of its price): what is bought, for whom, with which code, from where. Stored on the order, so a
    /// repeat of the same request finds it again. Hashed, so no address or code is readable from it.
    /// </summary>
    private static string BuildQuoteRequestKey(BillingQuoteRequest request, string productType, CartBeneficiary.Details? beneficiary)
    {
        static string Norm(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant();
        var parts = new[]
        {
            productType,
            Norm(request.PriceId),
            request.Quantity.ToString(CultureInfo.InvariantCulture),
            string.Join(",", (request.AddOnCodes ?? []).Select(Norm).Where(code => code.Length > 0).Order(StringComparer.Ordinal)),
            Norm(request.CouponCode),
            Norm(request.ParentSubscriptionId),
            Norm(beneficiary?.Email),
            Norm(request.Source),
            Norm(request.DisplayCurrency),
            Norm(request.Country),
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts)))).ToLowerInvariant()[..32];
    }

    /// <summary>
    /// The order a repeat of the same request should get: the newest one that is still open (not expired, not paid, not waiting
    /// for the activation gate) and whose money is not already settled or covered by another order. A genuine second purchase
    /// finds none of these and gets a new order, exactly as before.
    /// </summary>
    private async Task<BillingQuoteResponse?> TryReuseOpenQuoteAsync(string userId, string requestKey, DateTimeOffset now, CancellationToken ct)
    {
        if (!OetLearner.Api.Services.TunableConfig.Tunables.BillingQuoteReuseEnabled.Value)
        {
            return null;
        }

        var reusableUntil = now.AddSeconds(OetLearner.Api.Services.TunableConfig.Tunables.BillingQuoteReuseMinSeconds.Value);
        var candidates = await db.BillingQuotes
            .Where(q => q.UserId == userId
                && !q.ActivationHeldForSetup
                && (q.Status == BillingQuoteStatus.Created || q.Status == BillingQuoteStatus.Applied)
                && q.ExpiresAt > reusableUntil
                && q.SnapshotJson.Contains(requestKey))
            .OrderByDescending(q => q.CreatedAt)
            .Take(5)
            .ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            var payment = await DuplicatePaymentGuard.StatusAsync(db, candidate, ct);
            if (payment.IsOpen || (payment.State == OrderPaymentState.ReceiptPending && payment.CoveringOrderId == candidate.Id))
            {
                return DeserializeQuoteResponse(candidate);
            }
        }

        return null;
    }

    private static BillingQuoteResponse DeserializeQuoteResponse(BillingQuote quote)
    {
        var snapshot = JsonSupport.Deserialize<Dictionary<string, object?>>(quote.SnapshotJson, new Dictionary<string, object?>());
        var items = snapshot.TryGetValue("items", out var itemsValue)
            ? JsonSupport.Deserialize<List<BillingQuoteLineItem>>(JsonSupport.Serialize(itemsValue), [])
            : [];
        var validation = snapshot.TryGetValue("validation", out var validationValue)
            ? JsonSupport.Deserialize<Dictionary<string, object?>>(JsonSupport.Serialize(validationValue), new Dictionary<string, object?>())
            : new Dictionary<string, object?>();

        return new BillingQuoteResponse(
            quote.Id,
            quote.Status.ToString().ToLowerInvariant(),
            quote.Currency,
            quote.SubtotalAmount,
            quote.DiscountAmount,
            quote.TotalAmount,
            quote.PlanCode,
            quote.CouponCode,
            JsonSupport.Deserialize<List<string>>(quote.AddOnCodesJson, []),
            items,
            quote.ExpiresAt,
            snapshot.TryGetValue("summary", out var summaryValue) ? summaryValue?.ToString() ?? string.Empty : string.Empty,
            validation);
    }

    private sealed record BillingCatalogVersionRef(string Id, int VersionNumber);

    private sealed class BillingQuoteCatalogSnapshot
    {
        public int SchemaVersion { get; set; } = 2;
        public DateTimeOffset CapturedAt { get; set; }
        public BillingQuotePlanSnapshot? Plan { get; set; }
        /// <summary>The cart's further course packages (the order's first plan is <see cref="Plan"/>). Each becomes its own subscription at completion.</summary>
        public List<BillingQuotePlanSnapshot> ExtraPlans { get; set; } = [];
        public List<BillingQuoteAddOnSnapshot> AddOns { get; set; } = [];
        public BillingQuoteCouponSnapshot? Coupon { get; set; }
    }

    private sealed class BillingQuotePlanSnapshot
    {
        public string Code { get; set; } = string.Empty;
        public string? VersionId { get; set; }
        public int? VersionNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public string Currency { get; set; } = "AUD";
        public string Interval { get; set; } = "month";
        public int DurationMonths { get; set; }
        public int IncludedCredits { get; set; }
        public int BundledAiCredits { get; set; }
    }

    private sealed class BillingQuoteAddOnSnapshot
    {
        public string Code { get; set; } = string.Empty;
        public string? VersionId { get; set; }
        public int? VersionNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public string Currency { get; set; } = "AUD";
        public string Interval { get; set; } = "one_time";
        public bool IsRecurring { get; set; }
        public int DurationDays { get; set; }
        public int GrantCredits { get; set; }
        public string GrantEntitlementsJson { get; set; } = "{}";
    }

    private sealed class BillingQuoteCouponSnapshot
    {
        public string Code { get; set; } = string.Empty;
        public string? VersionId { get; set; }
        public int? VersionNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public string DiscountType { get; set; } = string.Empty;
        public decimal DiscountValue { get; set; }
        public decimal DiscountAmount { get; set; }
        public string Currency { get; set; } = "AUD";

        // Owner handover 2 Nov 2026, section 09: what the order record keeps about the code so it can be audited later.
        /// <summary>Discount mode: percentage | fixed | final_price.</summary>
        public string Mode { get; set; } = string.Empty;
        /// <summary>all | selected.</summary>
        public string Scope { get; set; } = string.Empty;
        /// <summary>The product codes the code was applied to.</summary>
        public List<string> EligibleProductCodes { get; set; } = [];
        /// <summary>Total before the code, and what is payable after it.</summary>
        public decimal OriginalTotal { get; set; }
        public decimal PayableTotal { get; set; }
        /// <summary>Per line: original price, saving, payable.</summary>
        public List<BillingQuoteCouponLineSnapshot> Lines { get; set; } = [];
    }

    private sealed class BillingQuoteCouponLineSnapshot
    {
        public string Kind { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public decimal Original { get; set; }
        public decimal Discount { get; set; }
        public decimal Payable { get; set; }
    }

    private static ApiException CouponRejected(CouponRejection rejection)
        => ApiException.Validation(rejection.Code, rejection.Message, [new ApiFieldError("couponCode", rejection.Key, rejection.Hint)]);

    private static BillingQuoteCatalogSnapshot BuildQuoteCatalogSnapshot(
        DateTimeOffset capturedAt,
        BillingPlan? plan,
        BillingCatalogVersionRef? planVersion,
        IEnumerable<BillingAddOn> addOns,
        IReadOnlyDictionary<string, BillingCatalogVersionRef> addOnVersions,
        BillingCoupon? coupon,
        BillingCatalogVersionRef? couponVersion,
        decimal discountAmount,
        CouponPriceResult? couponPricing = null,
        decimal? payableTotal = null,
        IReadOnlyList<(BillingPlan Plan, BillingCatalogVersionRef? Version)>? extraPlans = null)
        => new()
        {
            SchemaVersion = 2,
            CapturedAt = capturedAt,
            ExtraPlans = (extraPlans ?? []).Select(extra => new BillingQuotePlanSnapshot
            {
                Code = extra.Plan.Code,
                VersionId = extra.Version?.Id,
                VersionNumber = extra.Version?.VersionNumber,
                Name = extra.Plan.Name,
                Price = extra.Plan.Price,
                Currency = extra.Plan.Currency,
                Interval = extra.Plan.Interval,
                DurationMonths = extra.Plan.DurationMonths,
                IncludedCredits = extra.Plan.IncludedCredits,
                BundledAiCredits = extra.Plan.BundledAiCredits
            }).ToList(),
            Plan = plan is null
                ? null
                : new BillingQuotePlanSnapshot
                {
                    Code = plan.Code,
                    VersionId = planVersion?.Id,
                    VersionNumber = planVersion?.VersionNumber,
                    Name = plan.Name,
                    Price = plan.Price,
                    Currency = plan.Currency,
                    Interval = plan.Interval,
                    DurationMonths = plan.DurationMonths,
                    IncludedCredits = plan.IncludedCredits,
                    BundledAiCredits = plan.BundledAiCredits
                },
            AddOns = addOns.Select(addOn => new BillingQuoteAddOnSnapshot
            {
                Code = addOn.Code,
                VersionId = addOnVersions.TryGetValue(addOn.Code, out var addOnVersion) ? addOnVersion.Id : null,
                VersionNumber = addOnVersions.TryGetValue(addOn.Code, out addOnVersion) ? addOnVersion.VersionNumber : null,
                Name = addOn.Name,
                Price = addOn.Price,
                Currency = addOn.Currency,
                Interval = addOn.Interval,
                IsRecurring = addOn.IsRecurring,
                DurationDays = addOn.DurationDays,
                GrantCredits = addOn.GrantCredits,
                GrantEntitlementsJson = addOn.GrantEntitlementsJson
            }).ToList(),
            Coupon = coupon is null
                ? null
                : new BillingQuoteCouponSnapshot
                {
                    Code = coupon.Code,
                    VersionId = couponVersion?.Id,
                    VersionNumber = couponVersion?.VersionNumber,
                    Name = coupon.Name,
                    DiscountType = coupon.DiscountType.ToString(),
                    DiscountValue = coupon.DiscountValue,
                    DiscountAmount = discountAmount,
                    Currency = coupon.Currency,
                    Mode = CouponRules.ModeName(coupon.DiscountType),
                    Scope = CouponTerms.From(coupon).AppliesToAll ? "all" : "selected",
                    EligibleProductCodes = couponPricing?.EligibleCodes.ToList() ?? [],
                    OriginalTotal = couponPricing?.Subtotal ?? 0m,
                    PayableTotal = payableTotal ?? couponPricing?.Total ?? 0m,
                    Lines = couponPricing?.Lines
                        .Select(line => new BillingQuoteCouponLineSnapshot
                        {
                            Kind = line.Kind,
                            Code = line.Code,
                            Original = line.ListAmount,
                            Discount = line.Discount,
                            Payable = line.PayableAmount,
                        })
                        .ToList() ?? [],
                }
        };

    private static BillingQuoteCatalogSnapshot? DeserializeQuoteCatalogSnapshot(BillingQuote quote)
    {
        var snapshot = JsonSupport.Deserialize<Dictionary<string, object?>>(quote.SnapshotJson, new Dictionary<string, object?>());
        if (!snapshot.TryGetValue("catalog", out var catalogValue) || catalogValue is null)
        {
            return null;
        }

        var catalog = JsonSupport.Deserialize<BillingQuoteCatalogSnapshot?>(JsonSupport.Serialize(catalogValue), null);
        return catalog is null || (catalog.Plan is null && catalog.AddOns.Count == 0 && catalog.Coupon is null)
            ? null
            : catalog;
    }

    private async Task<BillingQuoteResponse> BuildBillingQuoteAsync(
        string userId,
        BillingQuoteRequest request,
        CancellationToken cancellationToken,
        bool persistQuote)
    {
        var normalizedProductType = (request.ProductType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedProductType is not ("review_credits" or "plan_purchase" or "plan_upgrade" or "plan_downgrade" or "addon_purchase"))
        {
            throw ApiException.Validation(
                "unsupported_checkout_product",
                $"Unsupported checkout product '{request.ProductType}'.",
                [new ApiFieldError("productType", "unsupported", "Only supported learner checkout products can be quoted.")]);
        }

        if (request.Quantity <= 0)
        {
            throw ApiException.Validation(
                "invalid_checkout_quantity",
                "Checkout quantity must be greater than zero.",
                [new ApiFieldError("quantity", "invalid", "Choose a checkout quantity greater than zero.")]);
        }

        if (normalizedProductType is "plan_purchase" or "plan_upgrade" or "plan_downgrade" or "addon_purchase"
            && string.IsNullOrWhiteSpace(request.PriceId))
        {
            throw ApiException.Validation(
                "target_item_required",
                "A target plan or add-on id is required for this checkout.",
                [new ApiFieldError("priceId", "required", "Choose the plan or add-on you want to purchase.")]);
        }

        var now = DateTimeOffset.UtcNow;
        var parentSubscriptionId = request.ParentSubscriptionId?.Trim();

        // An order for ANOTHER candidate (owner brief 13 Nov 2026): the buyer's own holdings, profession and eligibility are not
        // checked (they describe the buyer, not the friend), and nothing is ever granted to the buyer - see CartBeneficiary.
        var beneficiary = CartBeneficiary.Validate(request.Beneficiary, (await EnsureUserAsync(userId, cancellationToken)).Email);
        if (beneficiary is not null && (normalizedProductType is "plan_upgrade" or "plan_downgrade" or "review_credits"))
        {
            throw ApiException.Validation(
                "beneficiary_not_supported",
                "An upgrade or a credit top-up applies to your own account, so it cannot be bought for another candidate.",
                [new ApiFieldError("beneficiaryEmail", "not_supported", "Remove the other candidate's details, or buy a package or add-on instead.")]);
        }

        // The same request again (a refresh, a second tab, a retry) answers with the order that is still open instead of minting
        // another one (owner QA 2 Dec 2026). Computed before parentSubscriptionId is resolved below, from the request alone.
        var requestKey = BuildQuoteRequestKey(request, normalizedProductType, beneficiary);

        if (beneficiary is not null)
        {
            parentSubscriptionId = null;
        }

        BillingAddOn? quotedAddOn = null;
        if (normalizedProductType == "addon_purchase")
        {
            if (string.IsNullOrWhiteSpace(request.PriceId))
            {
                throw ApiException.Validation(
                    "target_addon_required",
                    "A target add-on id is required for add-on purchases.",
                    [new ApiFieldError("priceId", "required", "Choose the add-on you want to purchase.")]);
            }

            quotedAddOn = await FindPurchasableBillingAddOnAsync(request.PriceId, cancellationToken)
                ?? throw ApiException.Validation(
                    "unknown_addon",
                    $"Unknown billing add-on '{request.PriceId}'.",
                    [new ApiFieldError("priceId", "unknown", "Choose a published add-on.")]);

            if (quotedAddOn.RequiresEligibleParent)
            {
                // Owner final decision 13 Nov 2026 ("Unrestricted cart"): parent-course eligibility never blocks a purchase. A
                // qualifying enrolment is still preferred as the one the add-on hangs off, a parent the buyer named is honoured
                // as named, and with neither the add-on hangs off a live course or the hidden stand-alone container below.
                // Only a Tutor Book the buyer already holds is still refused (a double charge for the same book).
                var eligibility = addonEligibilityService ?? new AddonEligibilityService(db);
                var eligibilityResult = await eligibility.ResolveAsync(userId, quotedAddOn.Code, cancellationToken);
                if (beneficiary is null && !eligibilityResult.Eligible && string.Equals(eligibilityResult.Reason, "addon_already_owned", StringComparison.Ordinal))
                {
                    throw ApiException.Validation(
                        "addon_already_owned",
                        "The selected add-on is already on your account.",
                        [new ApiFieldError("priceId", "already_owned", "This add-on is already active, so nothing was charged.")]);
                }

                if (eligibilityResult.Eligible && string.IsNullOrWhiteSpace(parentSubscriptionId))
                {
                    // One qualifying enrolment is enough (owner handover 2 Nov 2026); with several, the longest-lived is listed first.
                    parentSubscriptionId = eligibilityResult.EligibleParents[0].SubscriptionId;
                }
            }
        }

        if (persistQuote && normalizedProductType == "addon_purchase"
            && await TryReuseOpenQuoteAsync(userId, requestKey, now, cancellationToken) is { } reusedAddOnQuote)
        {
            return reusedAddOnQuote;
        }

        var subscriptionQuery = db.Subscriptions.Where(x => x.UserId == userId);
        Subscription? subscription;
        if (!string.IsNullOrWhiteSpace(parentSubscriptionId))
        {
            subscription = await subscriptionQuery.FirstOrDefaultAsync(x => x.Id == parentSubscriptionId, cancellationToken);
        }
        else if (quotedAddOn is not null)
        {
            // Quick Check / Exam Prep Pro / OET Mastery / skill packs / mocks:
            // hang off a live course if one exists, otherwise the hidden
            // standalone-addon container. Never scaffold the cheapest Full Course.
            subscription = beneficiary is not null ? null : await subscriptionQuery
                .Where(s => s.PlanId != Subscription.StandaloneAddonPlanId
                    && (s.Status == SubscriptionStatus.Active
                        || s.Status == SubscriptionStatus.Trial
                        || s.Status == SubscriptionStatus.FreezeRequested))
                .OrderByDescending(s => s.ChangedAt)
                .FirstOrDefaultAsync(cancellationToken);
            subscription ??= await StandaloneAddonSubscriptions.EnsureAsync(
                db, userId, now, cancellationToken, SubscriptionStatus.Draft);
        }
        else
        {
            subscription = await subscriptionQuery.FirstOrDefaultAsync(cancellationToken);
        }

        if (subscription is null && normalizedProductType == "addon_purchase" && !string.IsNullOrWhiteSpace(parentSubscriptionId))
        {
            throw ApiException.Validation(
                "parent_subscription_not_found",
                "The selected parent enrolment could not be found.",
                [new ApiFieldError("parentSubscriptionId", "unknown", "Choose an eligible parent enrolment.")]);
        }
        if (subscription is null)
        {
            var defaultPlan = await db.BillingPlans.AsNoTracking()
                .Where(plan => plan.Status == BillingPlanStatus.Active)
                .OrderBy(plan => plan.DisplayOrder)
                .ThenBy(plan => plan.Price)
                .FirstOrDefaultAsync(cancellationToken)
                ?? await db.BillingPlans.AsNoTracking()
                    .OrderBy(plan => plan.DisplayOrder)
                    .ThenBy(plan => plan.Price)
                    .FirstOrDefaultAsync(cancellationToken)
                ?? throw ApiException.NotFound(
                    "billing_plan_not_found",
                    "No billing plan is available for checkout.");

            // A brand-new learner with no prior subscription needs a parent row so
            // this quote (and any add-on items) have something to hang off. It is a
            // pre-payment DRAFT only — it MUST NOT become Pending, must not confer
            // entitlements, and must remain hidden from learner/admin views until a
            // successful payment completes. Before success = Draft only; after success
            // ApplyCheckoutCompletionAsync moves Draft → Pending (admin approval
            // required) or Draft → Active (automatic access). Pending is never created
            // before a successful payment.
            subscription = new Subscription
            {
                Id = TruncateIdentifier($"sub-{Guid.NewGuid():N}"),
                UserId = userId,
                PlanId = defaultPlan.Code,
                Status = SubscriptionStatus.Draft,
                NextRenewalAt = now.AddMonths(Math.Max(defaultPlan.DurationMonths, 1)),
                StartedAt = now,
                ChangedAt = now,
                PriceAmount = defaultPlan.Price,
                Currency = defaultPlan.Currency,
                Interval = defaultPlan.Interval
            };

            db.Subscriptions.Add(subscription);
            await db.SaveChangesAsync(cancellationToken);
        }
        var currentPlan = await FindBillingPlanAsync(subscription.PlanId, cancellationToken);
        var addOnCodes = NormalizeCodes(request.AddOnCodes);
        var items = new List<BillingQuoteLineItem>();
        BillingPlan? snapshotPlan = null;
        var snapshotAddOns = new List<BillingAddOn>();
        var extraPlans = new List<BillingPlan>();
        decimal subtotal;
        string? planCode = null;
        string summary;

        if (normalizedProductType is "plan_purchase" or "plan_upgrade" or "plan_downgrade")
        {
            if (string.IsNullOrWhiteSpace(request.PriceId))
            {
                throw ApiException.Validation(
                    "target_plan_required",
                    "A target plan id is required for plan changes.",
                    [new ApiFieldError("priceId", "required", "Choose the plan you want to switch to.")]);
            }

            var targetPlan = await FindPurchasableBillingPlanAsync(request.PriceId, cancellationToken)
                ?? throw ApiException.Validation(
                    "unknown_plan",
                    $"Unknown billing plan '{request.PriceId}'.",
                    [new ApiFieldError("priceId", "unknown", "Choose a published billing plan.")]);

            AdminService.EnsurePlanCanStartNewSubscription(targetPlan);
            if (beneficiary is null)
            {
                await EnsurePlanMatchesLearnerProfessionAsync(
                    await EnsureUserAsync(userId, cancellationToken),
                    targetPlan,
                    cancellationToken);
            }

            // Full Course / Crash bundles: refuse an owned / lower / must-upgrade purchase before any scaffold is touched,
            // and find the lower tier an upgrade pays the difference from.
            var bundleUpgradeFrom = beneficiary is null
                ? await ResolveBundleUpgradeReferenceAsync(userId, targetPlan, normalizedProductType, cancellationToken)
                : null;

            // The Tutor Book an upgrade starts from belongs to the very subscription this order replaces, so it never blocks
            // the upgrade (165 to 220 would otherwise be refused for already owning the TutorBook).
            if (beneficiary is null && targetPlan.BundledTutorBook && bundleUpgradeFrom is null && await UserOwnsTutorBookAsync(userId, cancellationToken))
            {
                throw ApiException.Validation(
                    "tutor_book_already_owned",
                    "Your account already has Tutor Book access.",
                    [new ApiFieldError("priceId", "already_owned", "Choose the course-only option or contact support.")]);
            }

            // Every refusal above has passed, so an order that is still open for this very request is the answer: no new quote and
            // no new Draft subscription per refresh.
            if (persistQuote && normalizedProductType == "plan_purchase"
                && await TryReuseOpenQuoteAsync(userId, requestKey, now, cancellationToken) is { } reusedPlanQuote)
            {
                return reusedPlanQuote;
            }

            // A pre-payment Draft scaffold may be REUSED for this quote unless one of
            // its earlier quotes still matters. Previously any quote at all — even a
            // long-dead one from an abandoned checkout — forced a brand-new Draft row,
            // so three failed attempts left three Draft subscriptions on the learner
            // (owner P0 report, 15 Sep 2026).
            //
            // Deliberately still minting a new row when a prior quote is Completed (the
            // Draft is being promoted) or is STILL PAYABLE (Created/Applied and not yet
            // expired). A hosted gateway checkout URL outlives our page — see
            // ResolveReusableCheckoutUrl — so mutating a Draft that a live checkout can
            // still settle against would be a far worse defect than a spare row.
            var draftIsUncommitted = subscription.Status == SubscriptionStatus.Draft
                && !await db.BillingQuotes.AsNoTracking()
                    .AnyAsync(
                        quote => quote.SubscriptionId == subscription.Id
                            && (quote.Status == BillingQuoteStatus.Completed
                                || ((quote.Status == BillingQuoteStatus.Created
                                        || quote.Status == BillingQuoteStatus.Applied)
                                    && quote.ExpiresAt > now)),
                        cancellationToken);
            if (!draftIsUncommitted)
            {
                subscription = new Subscription
                {
                    Id = TruncateIdentifier($"sub-{Guid.NewGuid():N}"),
                    UserId = userId,
                    Status = SubscriptionStatus.Draft,
                    StartedAt = now,
                    ChangedAt = now,
                };
                db.Subscriptions.Add(subscription);
            }

            subscription.PlanId = targetPlan.Code;
            subscription.PriceAmount = targetPlan.Price;
            subscription.Currency = targetPlan.Currency;
            subscription.Interval = targetPlan.Interval;
            subscription.NextRenewalAt = now.AddMonths(Math.Max(targetPlan.DurationMonths, 1));
            subscription.AccessDurationDays = Math.Max(1, targetPlan.AccessDurationDays);

            planCode = targetPlan.Code;
            snapshotPlan = targetPlan;
            if (normalizedProductType == "plan_purchase" && bundleUpgradeFrom is null)
            {
                subtotal = Math.Round(targetPlan.Price * Math.Max(1, request.Quantity), 2, MidpointRounding.AwayFromZero);
                summary = $"{request.Quantity} x {targetPlan.Name}.";
            }
            else if (bundleUpgradeFrom is not null)
            {
                // Upgrade inside a bundle family (140 to 165 = 25, 165 to 220 = 55, 140 to 220 = 80; Crash 75 to 100 = 25,
                // 100 to 125 = 25, 75 to 125 = 50): the FULL difference, not the legacy half-difference. Everything the learner
                // has stays; fulfilment carries the remaining balances across.
                subtotal = Math.Max(0m, Math.Round(targetPlan.Price - bundleUpgradeFrom.Price, 2, MidpointRounding.AwayFromZero));
                summary = $"Upgrading from {bundleUpgradeFrom.Name} to {targetPlan.Name}: you pay the difference of {subtotal:0.00} {targetPlan.Currency}.";
            }
            else if (OetLearner.Api.Services.Entitlements.CourseBundlePolicy.IsBundlePlanCode(targetPlan.Code))
            {
                // A bundle with nothing in its family to upgrade from is an ordinary purchase at its own price: the legacy
                // half-difference against an unrelated plan must never discount a new bundle.
                subtotal = Math.Round(targetPlan.Price * Math.Max(1, request.Quantity), 2, MidpointRounding.AwayFromZero);
                summary = $"{request.Quantity} x {targetPlan.Name}.";
            }
            else
            {
                var referencePlan = currentPlan ?? targetPlan;
                var delta = targetPlan.Price - referencePlan.Price;
                subtotal = Math.Round(Math.Abs(delta) / 2m, 2, MidpointRounding.AwayFromZero);
                summary = normalizedProductType == "plan_upgrade"
                    ? $"Switching to {targetPlan.Name} increases your billing amount by {Math.Abs(delta):0.00} {targetPlan.Currency}."
                    : $"Switching to {targetPlan.Name} lowers your billing amount by {Math.Abs(delta):0.00} {targetPlan.Currency}.";
            }
            items.Add(new BillingQuoteLineItem(
                "plan",
                targetPlan.Code,
                targetPlan.Name,
                subtotal,
                targetPlan.Currency,
                Math.Max(1, request.Quantity),
                targetPlan.Description));

            // Cart (multi-item) checkout: a plan bought together with further course packages and/or
            // add-ons/AI packages. Every code after the primary arrives in AddOnCodes: a code that is a plan
            // becomes another plan line (owner brief 14 Nov 2026: several independent packages in one order,
            // each with its own subscription at completion), the rest become one-each add-on lines. The whole
            // cart is one payment, fulfilled by the ApplyCheckoutCompletionAsync loop. Only for a fresh plan
            // purchase — upgrades and downgrades price on a plan-price delta and never carry cart items.
            if (normalizedProductType == "plan_purchase")
            {
                var (extraPlanCodes, cartAddOnCodes) = await SplitCartPlanCodesAsync(request.AddOnCodes, targetPlan.Code, cancellationToken);
                subtotal += await AppendCartPlanItemsAsync(userId, targetPlan, extraPlanCodes, items, extraPlans, beneficiary is not null, cancellationToken);
                subtotal += await AppendCartAddOnItemsAsync(userId, cartAddOnCodes, planCode, currentPlan, items, snapshotAddOns, beneficiary is not null, cancellationToken);
                addOnCodes = NormalizeCodes(items.Where(line => line.Kind == "addon").Select(line => line.Code).ToList());
                if (items.Count > 1)
                {
                    summary = $"{items.Count} items in your cart.";
                }
            }
        }
        else if (normalizedProductType == "addon_purchase")
        {
            if (string.IsNullOrWhiteSpace(request.PriceId))
            {
                throw ApiException.Validation(
                    "target_addon_required",
                    "A target add-on id is required for add-on purchases.",
                    [new ApiFieldError("priceId", "required", "Choose the add-on you want to purchase.")]);
            }

            var addOn = await FindPurchasableBillingAddOnAsync(request.PriceId, cancellationToken)
                ?? throw ApiException.Validation(
                    "unknown_addon",
                    $"Unknown billing add-on '{request.PriceId}'.",
                    [new ApiFieldError("priceId", "unknown", "Choose a published add-on.")]);

            if (addOn.MaxQuantity is not null && request.Quantity > addOn.MaxQuantity.Value)
            {
                throw ApiException.Validation(
                    "addon_quantity_exceeded",
                    "The requested add-on quantity exceeds the allowed maximum.",
                    [new ApiFieldError("quantity", "max_exceeded", "Reduce the quantity and try again.")]);
            }

            snapshotAddOns.Add(addOn);
            planCode = currentPlan?.Code;
            var primaryLineAmount = Math.Round(addOn.Price * request.Quantity, 2, MidpointRounding.AwayFromZero);
            subtotal = primaryLineAmount;
            items.Add(new BillingQuoteLineItem(
                "addon",
                addOn.Code,
                addOn.Name,
                primaryLineAmount,
                addOn.Currency,
                request.Quantity,
                addOn.Description));

            // Cart (multi-item) checkout: any AddOnCodes beyond the primary priceId are
            // composed as additional one-each add-on line items in the SAME quote, so the
            // whole cart is charged in one payment and fulfilled by the existing
            // ApplyCheckoutCompletionAsync loop over the quote items. An empty AddOnCodes
            // list keeps the single add-on behaviour byte-for-byte.
            subtotal += await AppendCartAddOnItemsAsync(userId, request.AddOnCodes, addOn.Code, currentPlan, items, snapshotAddOns, beneficiary is not null, cancellationToken);
            addOnCodes = NormalizeCodes(items.Select(line => line.Code).ToList());
            summary = items.Count == 1
                ? $"{request.Quantity} x {addOn.Name}."
                : $"{items.Count} items in your cart.";
        }
        else
        {
            BillingAddOn? reviewPack = null;
            if (!string.IsNullOrWhiteSpace(request.PriceId))
            {
                reviewPack = await FindPurchasableBillingAddOnAsync(request.PriceId, cancellationToken)
                    ?? throw ApiException.Validation(
                        "unknown_addon",
                        $"Unknown billing add-on '{request.PriceId}'.",
                        [new ApiFieldError("priceId", "unknown", "Choose a published review credit pack.")]);

                if (!IsAddOnCompatibleWithPlan(reviewPack, currentPlan, eligibilityCheckedByCaller: false))
                {
                    throw ApiException.Validation(
                        "addon_incompatible",
                        "The selected review credit pack is not available for your current plan.",
                        [new ApiFieldError("priceId", "incompatible", "Choose a review credit pack that works with your current plan.")]);
                }
            }

            reviewPack ??= (await db.BillingAddOns.AsNoTracking()
                .Where(addOn => addOn.Status == BillingAddOnStatus.Active && addOn.GrantCredits == request.Quantity)
                .OrderBy(addOn => addOn.DisplayOrder)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(addOn => IsAddOnCompatibleWithPlan(addOn, currentPlan, eligibilityCheckedByCaller: false));

            reviewPack ??= (await db.BillingAddOns.AsNoTracking()
                .Where(addOn => addOn.Status == BillingAddOnStatus.Active && addOn.GrantCredits > 0)
                .OrderBy(addOn => addOn.DisplayOrder)
                .ThenBy(addOn => addOn.Price)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(addOn => IsAddOnCompatibleWithPlan(addOn, currentPlan, eligibilityCheckedByCaller: false))
                ?? throw ApiException.Validation(
                    "review_pack_unavailable",
                    "No review credit pack is available for the requested quantity.",
                    [new ApiFieldError("quantity", "unsupported", "Choose one of the available review credit packs.")]);

            addOnCodes = NormalizeCodes([reviewPack.Code]);
            snapshotAddOns.Add(reviewPack);
            planCode = currentPlan?.Code;
            subtotal = Math.Round(reviewPack.Price, 2, MidpointRounding.AwayFromZero);
            summary = $"Review credit pack: {reviewPack.GrantCredits} credits.";
            items.Add(new BillingQuoteLineItem(
                "addon",
                reviewPack.Code,
                reviewPack.Name,
                subtotal,
                reviewPack.Currency,
                1,
                reviewPack.Description));
        }

        // Mock Examination Centre products (owner brief 7 Dec 2026): release gate, approved price, computer-based acknowledgement,
        // eligible profession and unsold inventory, checked across every Mock line of the order before anything is quoted.
        var mockOrderLines = items
            .Where(line => string.Equals(line.Kind, "addon", StringComparison.OrdinalIgnoreCase))
            .Select(line => (AddOn: snapshotAddOns.FirstOrDefault(a => string.Equals(a.Code, line.Code, StringComparison.OrdinalIgnoreCase)), line.Quantity))
            .Where(line => line.AddOn is not null && OetLearner.Api.Services.MockExams.MockExamCommerce.IsMockExamProduct(line.AddOn.AddonKind))
            .Select(line => (line.AddOn!, line.Quantity))
            .ToList();
        if (mockOrderLines.Count > 0)
        {
            await OetLearner.Api.Services.MockExams.MockExamCommerce.EnsureOrderPurchasableAsync(
                db, userId, mockOrderLines, beneficiary is not null, cancellationToken);
        }

        // Apply any running pricing experiment for this product. A discount code replaces a price test, it never stacks with it
        // (owner handover 2 Nov 2026: one code at a time, no stacking with other codes or sales), so a quote that carries a code is
        // priced from the list prices and takes no experiment assignment.
        var expTargetType = normalizedProductType is "plan_upgrade" or "plan_downgrade" ? "plan" : "addon";
        var expTargetId = normalizedProductType is "plan_upgrade" or "plan_downgrade"
            ? (planCode ?? string.Empty)
            : (items.Count > 0 ? items[0].Code : string.Empty);
        var (experimentAssignmentId, priceMultiplier) = string.IsNullOrEmpty(expTargetId) || !string.IsNullOrWhiteSpace(request.CouponCode)
            ? (null, 1m)
            : await TryApplyPricingExperimentAsync(userId, expTargetType, expTargetId, cancellationToken);
        if (priceMultiplier != 1m && items.Count > 0)
        {
            subtotal = Math.Round(subtotal * priceMultiplier, 2, MidpointRounding.AwayFromZero);
            // Reflect adjusted price in the line item so the quote response is accurate.
            var item = items[0];
            items[0] = item with { Amount = subtotal };
        }

        BillingCoupon? coupon = null;
        decimal discount = 0m;
        var validation = new Dictionary<string, object?>
        {
            ["requestKey"] = requestKey,
            ["productType"] = normalizedProductType,
            ["subtotal"] = subtotal,
            ["planCode"] = planCode,
            ["addOnCodes"] = addOnCodes
        };

        if (beneficiary is not null)
        {
            // Saved with the order so every later step (payment, receipt, approval, admin screens) sees the same beneficiary. No
            // account is looked up or matched here: the admin finds the right account, and the buyer learns nothing about who is registered.
            validation["forOtherCandidate"] = true;
            validation["beneficiary"] = new Dictionary<string, object?>
            {
                ["name"] = beneficiary.Name,
                ["email"] = beneficiary.Email,
                ["note"] = beneficiary.Note,
            };
        }

        CouponPriceResult? couponPricing = null;
        if (!string.IsNullOrWhiteSpace(request.CouponCode))
        {
            // Owner handover 2 Nov 2026, sections 09 and 10: the server alone decides eligibility, status, schedule and price.
            // A code that cannot be applied raises its own distinct error and NEVER lowers the total.
            coupon = await FindBillingCouponAsync(request.CouponCode, cancellationToken);
            if (coupon is null)
            {
                throw ApiException.Validation(
                    "coupon_not_found",
                    "We could not find that code. Check the spelling and try again.",
                    [new ApiFieldError("couponCode", "unknown", "Enter a valid discount code.")]);
            }

            var couponTerms = CouponTerms.From(coupon);
            if (CouponRules.CheckWindow(couponTerms, now) is { } windowRejection)
            {
                throw CouponRejected(windowRejection);
            }

            var couponCurrency = items.FirstOrDefault()?.Currency ?? "GBP";
            couponPricing = CouponRules.Price(
                couponTerms,
                items.Select(line => new CouponPriceLine(line.Kind, line.Code, line.Name, line.Quantity, line.Amount)).ToList());

            if (couponPricing.EligibleCodes.Count == 0)
            {
                throw CouponRejected(new CouponRejection(
                    "coupon_not_applicable",
                    "This code only works on selected products, and none of the items in your order are included.",
                    "not_applicable",
                    "Choose a code that matches what you are buying."));
            }

            if (couponTerms.MinimumSubtotal is { } minimumBasket && subtotal < minimumBasket)
            {
                throw CouponRejected(new CouponRejection(
                    "coupon_minimum_not_met",
                    $"This code needs an order of at least {couponCurrency} {minimumBasket:0.00}. Your order is {couponCurrency} {subtotal:0.00}.",
                    "minimum_not_met",
                    "Add more to your order or use another code."));
            }

            // trial_extension_days and free_months shift subscription dates after checkout; they carry no price discount at quote time.
            discount = couponPricing.Discount;
            if (discount <= 0m && coupon.CouponVariant is not ("trial_extension_days" or "free_months"))
            {
                throw CouponRejected(new CouponRejection(
                    "coupon_no_saving",
                    "This code would not lower the price of what you are buying, so it was not applied.",
                    "no_saving",
                    "Your order stays at its current price."));
            }

            // The saving per line. Amount stays the price BEFORE the code, so the buyer sees original, saving and what they pay.
            for (var lineIndex = 0; lineIndex < items.Count && lineIndex < couponPricing.Lines.Count; lineIndex++)
            {
                items[lineIndex] = items[lineIndex] with
                {
                    DiscountAmount = couponPricing.Lines[lineIndex].Discount,
                    PayableAmount = couponPricing.Lines[lineIndex].PayableAmount,
                };
            }

            validation["couponCode"] = coupon.Code;
            validation["couponStatus"] = CouponRules.EffectiveStatus(couponTerms, coupon.RedemptionCount, now);
            validation["discountType"] = CouponRules.ModeName(coupon.DiscountType);
            validation["discountValue"] = coupon.DiscountValue;
            validation["discount"] = discount;
            validation["couponScope"] = couponTerms.AppliesToAll ? "all" : "selected";
            validation["couponEligibleCodes"] = couponPricing.EligibleCodes;
            validation["couponIneligibleItems"] = couponPricing.IneligibleNames;
            validation["couponOffer"] = CouponRules.DescribeOffer(couponTerms);
        }

        var total = Math.Max(0m, Math.Round(subtotal - discount, 2, MidpointRounding.AwayFromZero));
        var planVersion = snapshotPlan is null ? null : await ResolvePlanVersionRefAsync(snapshotPlan, cancellationToken);

        // How the plan being bought is handed over, so checkout can tell a WhatsApp/manual
        // buyer their order sits Pending Manual Fulfilment rather than implying access is
        // live the moment they pay (spec 2026-07-15 §2/§6.6). Read from the version locked
        // to this quote so a mid-flight admin edit cannot change an in-flight order. An
        // The Tutor Book add-on is also manual material: payment records the order
        // against its eligible parent course but never unlocks a platform module.
        var hasManualTutorBookAddon = snapshotAddOns.Any(addOn =>
            string.Equals(addOn.Code, "tutor-book-addon", StringComparison.OrdinalIgnoreCase));
        var extraPlanVersions = new List<(BillingPlan Plan, BillingCatalogVersionRef? Version)>();
        foreach (var extraPlan in extraPlans)
        {
            extraPlanVersions.Add((extraPlan, await ResolvePlanVersionRefAsync(extraPlan, cancellationToken)));
        }

        var quotedDeliveryMethod = snapshotPlan is null
            ? hasManualTutorBookAddon ? DeliveryMethods.ManualMaterial : DeliveryMethods.AutomaticWeb
            : await ResolvePlanDeliveryMethodAsync(planVersion?.Id, snapshotPlan.Code, cancellationToken);
        // One manual-delivery package in the cart makes the whole order a hand-over order for the learner's message.
        foreach (var (extraPlan, extraVersion) in extraPlanVersions)
        {
            var extraDelivery = await ResolvePlanDeliveryMethodAsync(extraVersion?.Id, extraPlan.Code, cancellationToken);
            if (DeliveryMethods.RequiresManualFulfilment(extraDelivery) && !DeliveryMethods.RequiresManualFulfilment(quotedDeliveryMethod))
            {
                quotedDeliveryMethod = extraDelivery;
            }
        }

        validation["deliveryMethod"] = quotedDeliveryMethod;
        if (extraPlans.Count > 0)
        {
            validation["extraPlanCodes"] = extraPlans.Select(extra => extra.Code).ToList();
        }
        validation["manualDeliveryRequired"] = hasManualTutorBookAddon
            || string.Equals(validation["deliveryMethod"]?.ToString(), DeliveryMethods.ManualMaterial, StringComparison.OrdinalIgnoreCase);
        if ((bool)validation["manualDeliveryRequired"])
        {
            // Support number is runtime-configurable (Admin > Settings > Support).
            const string quoteFallbackNumber = "447961725989";
            var configuredSupportNumber = runtimeSettings is null
                ? null
                : (await runtimeSettings.GetAsync(cancellationToken)).Support.WhatsAppNumber;
            var supportDigits = string.Concat((configuredSupportNumber ?? quoteFallbackNumber).Where(char.IsDigit));
            if (supportDigits.Length == 0) supportDigits = quoteFallbackNumber;
            validation["whatsAppUrl"] = $"https://wa.me/{supportDigits}";
        }

        var addOnVersions = new Dictionary<string, BillingCatalogVersionRef>(StringComparer.OrdinalIgnoreCase);
        foreach (var snapshotAddOn in snapshotAddOns)
        {
            var addOnVersion = await ResolveAddOnVersionRefAsync(snapshotAddOn, cancellationToken);
            if (addOnVersion is not null)
            {
                addOnVersions[snapshotAddOn.Code] = addOnVersion;
            }
        }

        var couponVersion = coupon is null ? null : await ResolveCouponVersionRefAsync(coupon, cancellationToken);
        var addOnVersionIdsJson = JsonSupport.Serialize(addOnVersions.ToDictionary(item => item.Key, item => item.Value.Id, StringComparer.OrdinalIgnoreCase));
        var quoteIdValue = $"quote-{Guid.NewGuid():N}";
        var quoteId = quoteIdValue[..Math.Min(64, quoteIdValue.Length)];
        var quote = new BillingQuote
        {
            Id = quoteId,
            UserId = userId,
            SubscriptionId = subscription.Id,
            PlanCode = planCode,
            PlanVersionId = planVersion?.Id,
            AddOnCodesJson = JsonSupport.Serialize(addOnCodes),
            AddOnVersionIdsJson = addOnVersionIdsJson,
            CouponCode = coupon?.Code,
            CouponVersionId = couponVersion?.Id,
            Currency = items.FirstOrDefault()?.Currency ?? subscription.Currency,
            SubtotalAmount = subtotal,
            DiscountAmount = discount,
            TotalAmount = total,
            Status = BillingQuoteStatus.Created,
            CreatedAt = now,
            ExpiresAt = now.Add(BillingQuoteDefaultLifetime),
            ExperimentAssignmentId = experimentAssignmentId,
            SnapshotJson = JsonSupport.Serialize(new
            {
                items,
                catalog = BuildQuoteCatalogSnapshot(now, snapshotPlan, planVersion, snapshotAddOns, addOnVersions, coupon, couponVersion, discount, couponPricing, total, extraPlanVersions),
                validation,
                summary,
                subtotal,
                discount,
                total
            })
        };

        if (persistQuote)
        {
            IDbContextTransaction? couponReservationTransaction = null;
            try
            {
                if (coupon is not null)
                {
                    couponReservationTransaction = await BeginTransactionIfNeededAsync(cancellationToken);
                    await LockBillingCouponForReservationAsync(coupon, now, cancellationToken);

                    // Under the lock: give back uses that can no longer become a sale, and this buyer's own earlier open reservation, so
                    // tapping Apply again replaces the reservation instead of adding another (and never fails the buyer's own limit).
                    var releasedStale = await BillingCouponLedger.ReleaseStaleReservationsAsync(db, coupon, now, cancellationToken);
                    var replacedOwn = await BillingCouponLedger.VoidOwnOpenReservationsAsync(db, coupon, userId, cancellationToken);
                    if (releasedStale + replacedOwn > 0)
                    {
                        await BillingCouponLedger.RecountAsync(db, coupon, now, cancellationToken);
                    }

                    var usedByBuyer = await BillingCouponLedger.CountAppliedAsync(db, coupon, userId, cancellationToken);
                    if (coupon.UsageLimitPerUser is not null && usedByBuyer >= coupon.UsageLimitPerUser.Value)
                    {
                        throw CouponRejected(new CouponRejection(
                            "coupon_user_limit",
                            coupon.UsageLimitPerUser.Value == 1
                                ? "You have already used this code."
                                : $"You have already used this code the {coupon.UsageLimitPerUser.Value} times it allows each person.",
                            "user_limit",
                            "Each person can use this code a limited number of times."));
                    }

                    // The total limit is enforced by one atomic UPDATE ... WHERE RedemptionCount < limit, so two buyers racing for the
                    // last use cannot both get it.
                    var couponReservation = await BillingCouponRedemptionAtomic.TryReserveAsync(db, coupon.Id, now, cancellationToken);
                    if (!couponReservation.Reserved)
                    {
                        var latestCoupon = await db.BillingCoupons.AsNoTracking().FirstOrDefaultAsync(item => item.Id == coupon.Id, cancellationToken);
                        var refusal = latestCoupon is null
                            ? new CouponRejection("coupon_not_found", "We could not find that code. Check the spelling and try again.", "unknown", "Enter a valid discount code.")
                            : CouponRules.CheckWindow(CouponTerms.From(latestCoupon), now);
                        throw CouponRejected(refusal ?? new CouponRejection(
                            "coupon_exhausted",
                            "This code has reached its usage limit.",
                            "usage_limit",
                            "Choose a different code."));
                    }
                }

                db.BillingQuotes.Add(quote);
                db.BillingEvents.Add(new BillingEvent
                {
                    Id = $"bill-evt-{Guid.NewGuid():N}",
                    UserId = userId,
                    SubscriptionId = subscription.Id,
                    QuoteId = quote.Id,
                    EventType = "billing_quote_created",
                    EntityType = "BillingQuote",
                    EntityId = quote.Id,
                    PayloadJson = JsonSupport.Serialize(new { planCode, addOnCodes, couponCode = coupon?.Code, subtotal, discount, total }),
                    OccurredAt = now
                });

                if (coupon is not null)
                {
                    var redemptionIdValue = $"redemption-{Guid.NewGuid():N}";
                    db.BillingCouponRedemptions.Add(new BillingCouponRedemption
                    {
                        Id = redemptionIdValue[..Math.Min(64, redemptionIdValue.Length)],
                        CouponCode = coupon.Code,
                        CouponId = coupon.Id,
                        CouponVersionId = couponVersion?.Id,
                        UserId = userId,
                        QuoteId = quote.Id,
                        DiscountAmount = discount,
                        Currency = quote.Currency,
                        Status = BillingRedemptionStatus.Reserved,
                        RedeemedAt = now
                    });

                }

                await db.SaveChangesAsync(cancellationToken);
                await CommitIfOwnedAsync(couponReservationTransaction, cancellationToken);
            }
            finally
            {
                if (couponReservationTransaction is not null)
                {
                    await couponReservationTransaction.DisposeAsync();
                }
            }
        }

        return new BillingQuoteResponse(
            quote.Id,
            quote.Status.ToString().ToLowerInvariant(),
            quote.Currency,
            quote.SubtotalAmount,
            quote.DiscountAmount,
            quote.TotalAmount,
            quote.PlanCode,
            quote.CouponCode,
            addOnCodes,
            items,
            quote.ExpiresAt,
            summary,
            validation);
    }

    /// <summary>
    /// Composes the cart's add-ons (every code in <paramref name="cartAddOnCodes"/> except the primary <paramref name="primaryCode"/>)
    /// into the shared quote, returning the summed price of the appended lines so the caller can fold it into the subtotal. A code
    /// that appears N times is ONE line of quantity N (owner brief 13 Nov 2026: "additional quantities of the same item").
    /// Add-ons are never refused for the parent course the buyer holds or for the other items in the cart (the owner's "Unrestricted
    /// cart" decision): they hang off the order's own course, a live course or the stand-alone container. Only an unknown add-on
    /// and the add-on's own catalogue maximum quantity are refused. An empty list is a no-op, preserving single-item behaviour.
    /// </summary>
    private async Task<decimal> AppendCartAddOnItemsAsync(
        string userId,
        List<string>? cartAddOnCodes,
        string? primaryCode,
        BillingPlan? currentPlan,
        List<BillingQuoteLineItem> items,
        List<BillingAddOn> snapshotAddOns,
        bool forOtherCandidate,
        CancellationToken cancellationToken)
    {
        _ = currentPlan;
        var appendedTotal = 0m;
        var quantities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var raw in cartAddOnCodes ?? [])
        {
            var code = raw?.Trim();
            if (string.IsNullOrWhiteSpace(code)) continue;
            if (!string.IsNullOrWhiteSpace(primaryCode) && string.Equals(code, primaryCode, StringComparison.OrdinalIgnoreCase)) continue;
            if (snapshotAddOns.Any(existing => string.Equals(existing.Code, code, StringComparison.OrdinalIgnoreCase))) continue;
            if (!quantities.TryAdd(code, 1)) quantities[code]++; else order.Add(code);
        }

        foreach (var extraCode in order)
        {
            var quantity = quantities[extraCode];
            var extraAddOn = await FindPurchasableBillingAddOnAsync(extraCode, cancellationToken)
                ?? throw ApiException.Validation(
                    "unknown_addon",
                    $"Unknown billing add-on '{extraCode}'.",
                    [new ApiFieldError("addOnCodes", "unknown", "Remove the unavailable item from your cart.")]);

            // A Tutor Book the buyer already holds is the one add-on refused as a double charge, wherever it sits in the cart.
            if (!forOtherCandidate
                && extraAddOn.RequiresEligibleParent
                && string.Equals(extraAddOn.AddonKind, "tutor_book", StringComparison.OrdinalIgnoreCase))
            {
                var ownership = await (addonEligibilityService ?? new AddonEligibilityService(db)).ResolveAsync(userId, extraAddOn.Code, cancellationToken);
                if (!ownership.Eligible && string.Equals(ownership.Reason, "addon_already_owned", StringComparison.Ordinal))
                {
                    throw ApiException.Validation(
                        "addon_already_owned",
                        $"'{extraAddOn.Name}' is already on your account.",
                        [new ApiFieldError("addOnCodes", "already_owned", "Remove it from your cart: it is already active, so nothing would be gained.")]);
                }
            }

            if (extraAddOn.MaxQuantity is not null && quantity > extraAddOn.MaxQuantity.Value)
            {
                throw ApiException.Validation(
                    "addon_quantity_exceeded",
                    $"'{extraAddOn.Name}' allows at most {extraAddOn.MaxQuantity.Value} per order.",
                    [new ApiFieldError("addOnCodes", "max_exceeded", "Reduce the quantity of this item in your cart.")]);
            }

            var lineAmount = Math.Round(extraAddOn.Price * quantity, 2, MidpointRounding.AwayFromZero);
            appendedTotal += lineAmount;
            snapshotAddOns.Add(extraAddOn);
            items.Add(new BillingQuoteLineItem(
                "addon",
                extraAddOn.Code,
                extraAddOn.Name,
                lineAmount,
                extraAddOn.Currency,
                quantity,
                extraAddOn.Description));
        }

        return appendedTotal;
    }

    /// <summary>
    /// Splits the cart's extra codes into further course packages (a code that is a billing plan and not an add-on) and the
    /// rest (add-ons / AI packages). The primary plan's own code is dropped. Existence decides the split; whether a plan can be
    /// bought is enforced by <see cref="AppendCartPlanItemsAsync"/>.
    /// </summary>
    private async Task<(List<string> Plans, List<string> Others)> SplitCartPlanCodesAsync(
        List<string>? cartCodes,
        string primaryPlanCode,
        CancellationToken cancellationToken)
    {
        var plans = new List<string>();
        var others = new List<string>();
        var planCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in cartCodes ?? [])
        {
            var code = raw?.Trim();
            if (string.IsNullOrWhiteSpace(code)) continue;
            if (string.Equals(code, primaryPlanCode, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!planCache.TryGetValue(code, out var isPlan))
            {
                isPlan = await FindBillingAddOnAsync(code, cancellationToken) is null
                    && await FindBillingPlanAsync(code, cancellationToken) is not null;
                planCache[code] = isPlan;
            }

            if (isPlan)
            {
                if (!plans.Contains(code, StringComparer.OrdinalIgnoreCase)) plans.Add(code);
            }
            else
            {
                // A repeated add-on code is a quantity, never a duplicate to drop.
                others.Add(code);
            }
        }

        return (plans, others);
    }

    /// <summary>
    /// Adds each further course package of the cart as its own plan line (one each), applying to it the refusals a single plan
    /// purchase gets about the BUYER's own account (published, profession, bundle already owned / upgrade, Tutor Book already owned,
    /// one currency). No combination of packages is ever refused (owner brief 13 Nov 2026, "Unrestricted cart"): nothing in the cart
    /// blocks, replaces or removes anything else. Returns the summed price of the added lines.
    /// </summary>
    private async Task<decimal> AppendCartPlanItemsAsync(
        string userId,
        BillingPlan primaryPlan,
        List<string> extraPlanCodes,
        List<BillingQuoteLineItem> items,
        List<BillingPlan> extraPlans,
        bool forOtherCandidate,
        CancellationToken cancellationToken)
    {
        if (extraPlanCodes.Count == 0)
        {
            return 0m;
        }

        var user = await EnsureUserAsync(userId, cancellationToken);
        var appendedTotal = 0m;
        foreach (var code in extraPlanCodes)
        {
            var plan = await FindPurchasableBillingPlanAsync(code, cancellationToken)
                ?? throw ApiException.Validation(
                    "unknown_plan",
                    $"Unknown billing plan '{code}'.",
                    [new ApiFieldError("addOnCodes", "unknown", "Remove the unavailable package from your cart.")]);

            AdminService.EnsurePlanCanStartNewSubscription(plan);
            if (!forOtherCandidate)
            {
                await EnsurePlanMatchesLearnerProfessionAsync(user, plan, cancellationToken);
            }

            if (!string.Equals(plan.Currency, primaryPlan.Currency, StringComparison.OrdinalIgnoreCase))
            {
                throw ApiException.Validation(
                    "cart_currency_mismatch",
                    $"{plan.Name} is priced in {plan.Currency} and {primaryPlan.Name} in {primaryPlan.Currency}, so they cannot be paid for together.",
                    [new ApiFieldError("addOnCodes", "currency_mismatch", "Check these packages out separately.")]);
            }

            // Refuses a bundle already held / a lower tier / a plain purchase of a higher tier ("use Upgrade"); an upgrade that would
            // pay only the difference is priced on its own, never inside a cart.
            if (!forOtherCandidate && await ResolveBundleUpgradeReferenceAsync(userId, plan, "plan_purchase", cancellationToken) is not null)
            {
                throw ApiException.Validation(
                    "cart_item_requires_own_checkout",
                    $"{plan.Name} upgrades a course you already hold, so you pay only the difference. Check it out on its own.",
                    [new ApiFieldError("addOnCodes", "requires_own_checkout", "Remove it from this cart and use Upgrade on your current package.")]);
            }

            if (!forOtherCandidate && plan.BundledTutorBook && await UserOwnsTutorBookAsync(userId, cancellationToken))
            {
                throw ApiException.Validation(
                    "tutor_book_already_owned",
                    "Your account already has Tutor Book access.",
                    [new ApiFieldError("addOnCodes", "already_owned", "Choose the course-only option or contact support.")]);
            }

            extraPlans.Add(plan);
            var lineAmount = Math.Round(plan.Price, 2, MidpointRounding.AwayFromZero);
            appendedTotal += lineAmount;
            items.Add(new BillingQuoteLineItem("plan", plan.Code, plan.Name, lineAmount, plan.Currency, 1, plan.Description));
        }

        return appendedTotal;
    }

    private async Task ReleaseExpiredCouponReservationsAsync(BillingCoupon coupon, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var normalizedCouponCode = NormalizeBillingCode(coupon.Code);
        if (string.IsNullOrWhiteSpace(normalizedCouponCode))
        {
            return;
        }

        var expiredReservations = await db.BillingCouponRedemptions
            .Where(redemption => (redemption.CouponId == coupon.Id || (redemption.CouponId == null && redemption.CouponCode.ToLower() == normalizedCouponCode))
                && redemption.Status == BillingRedemptionStatus.Reserved
                && redemption.CheckoutSessionId == null)
            .Join(db.BillingQuotes,
                redemption => redemption.QuoteId,
                quote => quote.Id,
                (redemption, quote) => new { Redemption = redemption, Quote = quote })
            .Where(row => row.Quote.ExpiresAt < now
                && row.Quote.CheckoutSessionId == null
                && (row.Quote.Status == BillingQuoteStatus.Created || row.Quote.Status == BillingQuoteStatus.Expired))
            .ToListAsync(cancellationToken);

        if (expiredReservations.Count == 0)
        {
            return;
        }

        foreach (var row in expiredReservations)
        {
            row.Redemption.Status = BillingRedemptionStatus.Voided;
            row.Quote.Status = BillingQuoteStatus.Expired;
        }

        var releasedCouponKeys = GetCouponRedemptionCountKeys(expiredReservations.Select(row => row.Redemption));
        await db.SaveChangesAsync(cancellationToken);
        await RefreshCouponRedemptionCountsAsync(releasedCouponKeys, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<(string? CouponId, string CouponCode)>> ReleasePreCheckoutCouponReservationsForQuoteAsync(BillingQuote quote, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (quote.ExpiresAt >= now
            || quote.Status is not (BillingQuoteStatus.Created or BillingQuoteStatus.Expired)
            || !string.IsNullOrWhiteSpace(quote.CheckoutSessionId))
        {
            return [];
        }

        quote.Status = BillingQuoteStatus.Expired;

        var redemptions = await db.BillingCouponRedemptions
            .Where(redemption => redemption.QuoteId == quote.Id
                && redemption.Status == BillingRedemptionStatus.Reserved
                && redemption.CheckoutSessionId == null)
            .ToListAsync(cancellationToken);

        if (redemptions.Count == 0)
        {
            return [];
        }

        var releasedCouponKeys = GetCouponRedemptionCountKeys(redemptions);
        foreach (var redemption in redemptions)
        {
            redemption.Status = BillingRedemptionStatus.Voided;
        }

        return releasedCouponKeys;
    }

    private static List<(string? CouponId, string CouponCode)> GetCouponRedemptionCountKeys(IEnumerable<BillingCouponRedemption> releasedRedemptions)
        => releasedRedemptions
            .Select(redemption => (redemption.CouponId, CouponCode: NormalizeBillingCode(redemption.CouponCode)))
            .Where(key => !string.IsNullOrWhiteSpace(key.CouponId) || !string.IsNullOrWhiteSpace(key.CouponCode))
            .Distinct()
            .ToList();

    private async Task LockBillingCouponForReservationAsync(BillingCoupon coupon, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (db.Database.IsInMemory())
        {
            return;
        }

        var lockedCount = await db.BillingCoupons
            .Where(item => item.Id == coupon.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UpdatedAt, now), cancellationToken);

        if (lockedCount == 0)
        {
            throw ApiException.Validation(
                "coupon_not_found",
                "The coupon code could not be found.",
                [new ApiFieldError("couponCode", "unknown", "Enter a valid coupon code.")]);
        }
    }

    private async Task RefreshCouponRedemptionCountsAsync(IReadOnlyCollection<(string? CouponId, string CouponCode)> releasedCouponKeys, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (releasedCouponKeys.Count == 0)
        {
            return;
        }

        var couponIds = releasedCouponKeys
            .Where(key => !string.IsNullOrWhiteSpace(key.CouponId))
            .Select(key => key.CouponId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var legacyCouponCodes = releasedCouponKeys
            .Where(key => string.IsNullOrWhiteSpace(key.CouponId))
            .Select(key => key.CouponCode)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (couponIds.Count == 0 && legacyCouponCodes.Count == 0)
        {
            return;
        }

        var coupons = await db.BillingCoupons
            .Where(coupon => couponIds.Contains(coupon.Id) || legacyCouponCodes.Contains(coupon.Code.ToLower()))
            .ToListAsync(cancellationToken);

        foreach (var coupon in coupons)
        {
            coupon.RedemptionCount = await CountCouponRedemptionsAsync(coupon, userId: null, cancellationToken);
            coupon.UpdatedAt = now;
        }
    }
}

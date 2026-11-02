using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services;

// ════════════════════════════════════════════════════════════════════════════
//  Admin Panel > Marketing > Discount Codes (owner handover 2 Nov 2026, Part C)
//  Campaign lifecycle (publish, pause, resume, stop, duplicate, delete), the product picker, the campaign list and
//  detail, and the audit trail. Pricing rules live in CouponRules; reports and exports in AdminService.DiscountCodeReports.
// ════════════════════════════════════════════════════════════════════════════
public partial class AdminService
{
    /// <summary>Room for the selected plan and add-on code lists of one campaign (the columns were widened to 8192).</summary>
    private const int CouponCodeListJsonMaxLength = 8192;

    private async Task<BillingCoupon> FindBillingCouponForAdminAsync(string couponId, CancellationToken ct)
    {
        var key = (couponId ?? string.Empty).Trim();
        var normalized = key.ToLowerInvariant();
        return await db.BillingCoupons.FirstOrDefaultAsync(item => item.Id == key || item.Code.ToLower() == normalized, ct)
            ?? throw ApiException.NotFound("billing_coupon_not_found", "Discount code not found.");
    }

    /// <summary>True once a buyer has priced or used the code: from then on it is part of real orders.</summary>
    private async Task<bool> IsCouponCodeInUseAsync(BillingCoupon coupon, CancellationToken ct)
    {
        var normalized = BillingCouponLedger.Normalise(coupon.Code);
        var couponId = coupon.Id;
        if (await db.BillingCouponRedemptions.AsNoTracking()
                .AnyAsync(redemption => redemption.CouponId == couponId || redemption.CouponCode.ToLower() == normalized, ct))
        {
            return true;
        }

        return await db.BillingQuotes.AsNoTracking()
            .AnyAsync(quote => quote.CouponCode != null && quote.CouponCode.ToLower() == normalized, ct);
    }

    private static string DescribeCouponForAudit(BillingCoupon coupon)
    {
        var terms = CouponTerms.From(coupon);
        var scope = terms.AppliesToAll
            ? "all products"
            : $"{terms.PlanCodes.Count} plan(s) and {terms.AddOnCodes.Count} add-on(s) selected";
        var total = coupon.UsageLimitTotal is { } totalLimit ? totalLimit.ToString() : "no limit";
        var perUser = coupon.UsageLimitPerUser is { } userLimit ? userLimit.ToString() : "no limit";
        var minimum = coupon.MinimumSubtotal is { } min ? $"{coupon.Currency} {min:0.00}" : "none";
        return $"{CouponRules.DescribeOffer(terms)}; {scope}; status {coupon.Status}; runs {LondonTime.Format(coupon.StartsAt)} to {LondonTime.Format(coupon.EndsAt)} (UK time); "
               + $"total uses {total}; uses per candidate {perUser}; minimum basket {minimum}";
    }

    /// <summary>Starts a new immutable version for the campaign's CURRENT terms. Call it after the change, with the baseline made before it.</summary>
    private BillingCouponVersion AppendCouponVersion(BillingCoupon coupon, int latestVersionNumber, string adminId, string adminName, DateTimeOffset now)
    {
        var version = CreateBillingCouponVersion(coupon, latestVersionNumber + 1, adminId, adminName, now);
        coupon.ActiveVersionId = version.Id;
        coupon.LatestVersionId = version.Id;
        coupon.UpdatedAt = now;
        db.BillingCouponVersions.Add(version);
        return version;
    }

    // ── Lifecycle ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Runs one campaign action: <c>publish</c>, <c>pause</c>, <c>resume</c>, <c>stop</c>, <c>duplicate</c> or <c>delete</c>. Every action writes an
    /// audit event with the admin and starts a new pricing version where the terms change, so an open order keeps the terms it was priced on.
    /// </summary>
    public async Task<object> RunDiscountCodeActionAsync(
        string adminId,
        string adminName,
        string couponId,
        string action,
        AdminDiscountCodeActionRequest request,
        CancellationToken ct)
    {
        var coupon = await FindBillingCouponForAdminAsync(couponId, ct);
        var now = DateTimeOffset.UtcNow;
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var suffix = reason is null ? string.Empty : $" Reason: {reason}";

        switch ((action ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "publish":
                {
                    if (coupon.Status != BillingCouponStatus.Draft)
                    {
                        throw ActionNotAllowed("Only a draft can be published. Use Resume for a paused code.");
                    }

                    await GoLiveAsync(coupon, adminId, adminName, now, ct);
                    await LogAuditAsync(adminId, adminName, "Published", "BillingCoupon", coupon.Id, $"Published discount code {coupon.Code}: {DescribeCouponForAudit(coupon)}.{suffix}", ct);
                    return MapBillingCoupon(coupon);
                }
            case "resume":
                {
                    if (coupon.Status is not (BillingCouponStatus.Paused or BillingCouponStatus.Inactive))
                    {
                        throw ActionNotAllowed("Only a paused code can be resumed.");
                    }

                    await GoLiveAsync(coupon, adminId, adminName, now, ct);
                    await LogAuditAsync(adminId, adminName, "Resumed", "BillingCoupon", coupon.Id, $"Resumed discount code {coupon.Code}; it follows its schedule and limits again.{suffix}", ct);
                    return MapBillingCoupon(coupon);
                }
            case "pause":
                {
                    if (coupon.Status is not (BillingCouponStatus.Active or BillingCouponStatus.Scheduled))
                    {
                        throw ActionNotAllowed("Only a live or scheduled code can be paused.");
                    }

                    var latest = await EnsureBillingCouponVersionBaselineAsync(coupon, adminId, adminName, now, ct);
                    coupon.Status = BillingCouponStatus.Paused;
                    AppendCouponVersion(coupon, latest, adminId, adminName, now);
                    await db.SaveChangesAsync(ct);
                    await LogAuditAsync(adminId, adminName, "Paused", "BillingCoupon", coupon.Id, $"Paused discount code {coupon.Code}: no new uses until it is resumed.{suffix}", ct);
                    return MapBillingCoupon(coupon);
                }
            case "stop":
                {
                    if (coupon.Status is BillingCouponStatus.Expired or BillingCouponStatus.Archived)
                    {
                        throw ActionNotAllowed("This code has already ended.");
                    }

                    var latest = await EnsureBillingCouponVersionBaselineAsync(coupon, adminId, adminName, now, ct);
                    coupon.Status = BillingCouponStatus.Expired;
                    // Stopping ends the campaign now: it never runs past this moment, and a start that had not come yet is dropped.
                    if (coupon.EndsAt is null || coupon.EndsAt > now) coupon.EndsAt = now;
                    if (coupon.StartsAt is { } plannedStart && plannedStart > now) coupon.StartsAt = null;
                    AppendCouponVersion(coupon, latest, adminId, adminName, now);
                    await db.SaveChangesAsync(ct);
                    await LogAuditAsync(adminId, adminName, "Stopped", "BillingCoupon", coupon.Id, $"Stopped discount code {coupon.Code} at {LondonTime.Format(now)} (UK time). Orders already priced keep their price.{suffix}", ct);
                    return MapBillingCoupon(coupon);
                }
            case "duplicate":
                return await DuplicateDiscountCodeAsync(adminId, adminName, coupon, request, now, ct);
            case "delete":
                return await DeleteDiscountCodeAsync(adminId, adminName, coupon, now, suffix, ct);
            default:
                throw ApiException.Validation(
                    "discount_code_action_unknown",
                    $"Unknown discount code action '{action}'.",
                    [new ApiFieldError("action", "unknown", "Use publish, pause, resume, stop, duplicate or delete.")]);
        }
    }

    private static ApiException ActionNotAllowed(string message)
        => ApiException.Conflict("discount_code_action_not_allowed", message);

    /// <summary>Puts a draft or paused code on its schedule: Scheduled while its start is ahead, Active once it has started.</summary>
    private async Task GoLiveAsync(BillingCoupon coupon, string adminId, string adminName, DateTimeOffset now, CancellationToken ct)
    {
        var errors = new List<ApiFieldError>();
        if (string.IsNullOrWhiteSpace(coupon.Name))
        {
            AddCatalogError(errors, "name", "required", "Give the campaign a name first.");
        }

        if (coupon.EndsAt is { } end && end <= now)
        {
            AddCatalogError(errors, "endsAt", "past", "The end date and time has already passed. Edit the schedule before publishing.");
        }

        if (coupon.StartsAt is { } start && coupon.EndsAt is { } finish && start >= finish)
        {
            AddCatalogError(errors, "endsAt", "range", "The end date and time must be later than the start date and time.");
        }

        ThrowIfCatalogInvalid(errors, "billing_coupon_invalid", "This code cannot go live yet.");

        var latest = await EnsureBillingCouponVersionBaselineAsync(coupon, adminId, adminName, now, ct);
        coupon.Status = coupon.StartsAt is { } startsAt && startsAt > now ? BillingCouponStatus.Scheduled : BillingCouponStatus.Active;
        AppendCouponVersion(coupon, latest, adminId, adminName, now);
        await db.SaveChangesAsync(ct);
    }

    private async Task<object> DuplicateDiscountCodeAsync(
        string adminId,
        string adminName,
        BillingCoupon source,
        AdminDiscountCodeActionRequest request,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var requested = request.NewCode?.Trim();
        var baseCode = string.IsNullOrWhiteSpace(requested) ? $"{source.Code}-COPY" : requested;
        if (baseCode.Length > 60) baseCode = baseCode[..60];
        if (baseCode.Any(char.IsWhiteSpace))
        {
            throw ApiException.Validation(
                "billing_coupon_invalid",
                "Billing coupon catalog data is invalid.",
                [new ApiFieldError("newCode", "format", "A code must not contain spaces.")]);
        }

        var code = baseCode;
        for (var attempt = 2; attempt < 100; attempt++)
        {
            var normalized = code.ToLowerInvariant();
            if (!await db.BillingCoupons.AsNoTracking().AnyAsync(item => item.Code.ToLower() == normalized, ct)) break;
            if (!string.IsNullOrWhiteSpace(requested))
            {
                throw ApiException.Validation(
                    "billing_coupon_invalid",
                    "Billing coupon catalog data is invalid.",
                    [new ApiFieldError("newCode", "duplicate", "A discount code with this code already exists.")]);
            }

            code = $"{baseCode}{attempt}";
        }

        var (purpose, _) = CouponCampaignMeta.Read(source.VariantMetadataJson);
        var idValue = $"coupon-{Guid.NewGuid():N}";
        var copy = new BillingCoupon
        {
            Id = idValue[..Math.Min(64, idValue.Length)],
            Code = code,
            Name = string.IsNullOrWhiteSpace(request.NewName) ? TrimTo($"Copy of {source.Name}", 128) : TrimTo(request.NewName.Trim(), 128),
            Description = source.Description,
            DiscountType = source.DiscountType,
            DiscountValue = source.DiscountValue,
            Currency = source.Currency,
            // A copy starts as a draft with no schedule: set its dates, check it, then publish.
            Status = BillingCouponStatus.Draft,
            StartsAt = null,
            EndsAt = null,
            UsageLimitTotal = source.UsageLimitTotal,
            UsageLimitPerUser = source.UsageLimitPerUser,
            MinimumSubtotal = source.MinimumSubtotal,
            ApplicablePlanCodesJson = source.ApplicablePlanCodesJson,
            ApplicableAddOnCodesJson = source.ApplicableAddOnCodesJson,
            IsStackable = false,
            Notes = source.Notes,
            CouponVariant = source.CouponVariant,
            VariantMetadataJson = CouponCampaignMeta.Write(source.VariantMetadataJson, purpose, adminName),
            RedemptionCount = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };

        var version = CreateBillingCouponVersion(copy, 1, adminId, adminName, now);
        copy.ActiveVersionId = version.Id;
        copy.LatestVersionId = version.Id;
        db.BillingCoupons.Add(copy);
        db.BillingCouponVersions.Add(version);
        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName, "Duplicated", "BillingCoupon", copy.Id, $"Duplicated discount code {source.Code} as {copy.Code} (draft, no schedule): {DescribeCouponForAudit(copy)}", ct);
        return MapBillingCoupon(copy);
    }

    private static string TrimTo(string value, int max) => value.Length <= max ? value : value[..max];

    /// <summary>A code nobody has priced is removed; one with history is archived, so orders and reports keep their record.</summary>
    private async Task<object> DeleteDiscountCodeAsync(
        string adminId,
        string adminName,
        BillingCoupon coupon,
        DateTimeOffset now,
        string suffix,
        CancellationToken ct)
    {
        if (await IsCouponCodeInUseAsync(coupon, ct))
        {
            if (coupon.Status == BillingCouponStatus.Archived)
            {
                throw ActionNotAllowed("This code is already archived.");
            }

            var latest = await EnsureBillingCouponVersionBaselineAsync(coupon, adminId, adminName, now, ct);
            coupon.Status = BillingCouponStatus.Archived;
            AppendCouponVersion(coupon, latest, adminId, adminName, now);
            await db.SaveChangesAsync(ct);
            await LogAuditAsync(adminId, adminName, "Archived", "BillingCoupon", coupon.Id, $"Archived discount code {coupon.Code}: it has been used, so its record is kept for orders and reports.{suffix}", ct);
            return new { id = coupon.Id, code = coupon.Code, deleted = false, archived = true };
        }

        var couponId = coupon.Id;
        var code = coupon.Code;
        var name = coupon.Name;
        db.Entry(coupon).State = EntityState.Detached;

        await using var tx = await BeginTransactionIfNeededAsync(ct);
        // The version rows are protected from edits by an EF interceptor; SQL deletes bypass it, as for plans and add-ons.
        await db.BillingCouponVersions.Where(version => version.CouponId == couponId).ExecuteDeleteAsync(ct);
        await db.BillingCoupons.Where(item => item.Id == couponId).ExecuteDeleteAsync(ct);
        await LogAuditAsync(adminId, adminName, "Deleted", "BillingCoupon", couponId, $"Deleted discount code {code} ({name}); it had never been used.{suffix}", ct);
        await CommitIfOwnedAsync(tx, ct);
        return new { id = couponId, code, deleted = true, archived = false };
    }

    // ── Product picker ──────────────────────────────────────────────────────────

    /// <summary>The live catalogue the product picker lists: every plan (profession variants included) and add-on, grouped and searchable on the client.</summary>
    public async Task<object> GetDiscountCodeCatalogueAsync(CancellationToken ct)
    {
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(plan => plan.Status != BillingPlanStatus.Archived)
            .OrderBy(plan => plan.DisplayOrder).ThenBy(plan => plan.Name)
            .Select(plan => new
            {
                plan.Code,
                plan.Name,
                plan.Price,
                plan.Currency,
                plan.Profession,
                plan.ProductCategory,
                status = plan.Status.ToString().ToLowerInvariant(),
                plan.IsVisible,
            })
            .ToListAsync(ct);
        var addOns = await db.BillingAddOns.AsNoTracking()
            .Where(addOn => addOn.Status != BillingAddOnStatus.Archived)
            .OrderBy(addOn => addOn.DisplayOrder).ThenBy(addOn => addOn.Name)
            .Select(addOn => new
            {
                addOn.Code,
                addOn.Name,
                addOn.Price,
                addOn.Currency,
                addOn.AddonKind,
                addOn.AiPackageGroup,
                status = addOn.Status.ToString().ToLowerInvariant(),
            })
            .ToListAsync(ct);
        return new { plans, addOns };
    }

    // ── List, detail, audit ─────────────────────────────────────────────────────

    /// <summary>All campaigns with their live status, what each has earned and the KPI strip across them.</summary>
    public async Task<object> GetDiscountCodesAsync(string? status, string? search, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var coupons = await ToOrderedListDescendingAsync(db.BillingCoupons.AsNoTracking(), coupon => coupon.CreatedAt, ct);
        var metadata = await GetBillingCouponVersionMetadataAsync(coupons, ct);

        var ids = coupons.Select(coupon => coupon.Id).ToList();
        var rows = await db.BillingCouponRedemptions.AsNoTracking()
            .Where(redemption => redemption.CouponId != null && ids.Contains(redemption.CouponId!))
            .GroupBy(redemption => new { redemption.CouponId, redemption.Status })
            .Select(group => new { group.Key.CouponId, group.Key.Status, Count = group.Count(), Discount = group.Sum(item => item.DiscountAmount) })
            .ToListAsync(ct);

        var wanted = (status ?? string.Empty).Trim().ToLowerInvariant();
        var needle = (search ?? string.Empty).Trim().ToLowerInvariant();
        var items = new List<object>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var applied = 0;
        var reserved = 0;
        var discountGiven = 0m;
        foreach (var coupon in coupons)
        {
            var terms = CouponTerms.From(coupon);
            var effective = CouponRules.EffectiveStatus(terms, coupon.RedemptionCount, now);
            counts[effective] = counts.GetValueOrDefault(effective) + 1;

            var mine = rows.Where(row => row.CouponId == coupon.Id).ToList();
            var couponApplied = mine.Where(row => row.Status == BillingRedemptionStatus.Applied).Sum(row => row.Count);
            var couponReserved = mine.Where(row => row.Status == BillingRedemptionStatus.Reserved).Sum(row => row.Count);
            var couponDiscount = mine.Where(row => row.Status == BillingRedemptionStatus.Applied).Sum(row => row.Discount);
            applied += couponApplied;
            reserved += couponReserved;
            discountGiven += couponDiscount;

            if (wanted.Length > 0 && wanted != "all" && wanted != effective) continue;
            if (needle.Length > 0
                && !coupon.Code.ToLowerInvariant().Contains(needle)
                && !coupon.Name.ToLowerInvariant().Contains(needle)) continue;

            object map = MapBillingCoupon(coupon, metadata.TryGetValue(coupon.Id, out var meta) ? meta : EmptyBillingCatalogVersionMetadata);
            items.Add(new
            {
                coupon = map,
                appliedRedemptions = couponApplied,
                reservedRedemptions = couponReserved,
                discountGiven = couponDiscount,
            });
        }

        return new
        {
            items,
            kpis = new
            {
                campaigns = coupons.Count,
                active = counts.GetValueOrDefault(CouponStatusNames.Active),
                scheduled = counts.GetValueOrDefault(CouponStatusNames.Scheduled),
                paused = counts.GetValueOrDefault(CouponStatusNames.Paused),
                ended = counts.GetValueOrDefault(CouponStatusNames.Expired) + counts.GetValueOrDefault(CouponStatusNames.Exhausted),
                appliedRedemptions = applied,
                reservedRedemptions = reserved,
                discountGiven,
            },
        };
    }

    public async Task<object> GetDiscountCodeAsync(string couponId, CancellationToken ct)
    {
        var coupon = await FindBillingCouponForAdminAsync(couponId, ct);
        db.Entry(coupon).State = EntityState.Detached;
        var firstVersion = await db.BillingCouponVersions.AsNoTracking()
            .Where(version => version.CouponId == coupon.Id)
            .OrderBy(version => version.VersionNumber)
            .FirstOrDefaultAsync(ct);
        var latestVersion = await db.BillingCouponVersions.AsNoTracking()
            .Where(version => version.CouponId == coupon.Id)
            .OrderByDescending(version => version.VersionNumber)
            .FirstOrDefaultAsync(ct);
        var metadata = await GetBillingCouponVersionMetadataAsync([coupon], ct);
        return new
        {
            coupon = MapBillingCoupon(coupon, metadata.TryGetValue(coupon.Id, out var meta) ? meta : EmptyBillingCatalogVersionMetadata),
            createdByName = firstVersion?.CreatedByAdminName,
            lastEditedByName = latestVersion?.CreatedByAdminName,
            lastEditedAt = latestVersion?.CreatedAt,
        };
    }

    public async Task<object> GetDiscountCodeAuditAsync(string couponId, CancellationToken ct)
    {
        var coupon = await FindBillingCouponForAdminAsync(couponId, ct);
        var id = coupon.Id;
        var events = await ToOrderedListDescendingAsync(
            db.AuditEvents.AsNoTracking().Where(item => item.ResourceType == "BillingCoupon" && item.ResourceId == id),
            item => item.OccurredAt,
            ct,
            take: 200);
        return new
        {
            items = events.Select(item => new
            {
                item.Id,
                timestamp = item.OccurredAt,
                timestampLondon = LondonTime.Format(item.OccurredAt),
                actor = item.ActorName,
                actorId = item.ActorId,
                action = item.Action,
                details = item.Details,
            }).ToList(),
        };
    }
}

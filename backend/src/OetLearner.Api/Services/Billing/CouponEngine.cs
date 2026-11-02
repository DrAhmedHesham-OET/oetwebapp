using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>Plain wire names of the campaign statuses (the admin screens and the exports use these).</summary>
public static class CouponStatusNames
{
    public const string Draft = "draft";
    public const string Scheduled = "scheduled";
    public const string Active = "active";
    public const string Paused = "paused";
    public const string Expired = "expired";
    public const string Exhausted = "exhausted";
    public const string Archived = "archived";
}

/// <summary>
/// Why a code was refused, in words a buyer or an admin can act on. <see cref="Code"/> is the distinct error code the checkout
/// shows next to the coupon box (always starts with <c>coupon_</c>), <see cref="Key"/> the field-error key.
/// </summary>
public sealed record CouponRejection(string Code, string Message, string Key, string Hint);

/// <summary>The terms of a campaign that decide whether and how it prices an order. Built from the live coupon row.</summary>
public sealed record CouponTerms(
    string Code,
    BillingDiscountType DiscountType,
    decimal DiscountValue,
    string Currency,
    BillingCouponStatus Status,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt,
    int? UsageLimitTotal,
    int? UsageLimitPerUser,
    decimal? MinimumSubtotal,
    IReadOnlyList<string> PlanCodes,
    IReadOnlyList<string> AddOnCodes,
    string CouponVariant)
{
    /// <summary>No product is selected: the campaign covers every product (the explicit "ALL" choice).</summary>
    public bool AppliesToAll => PlanCodes.Count == 0 && AddOnCodes.Count == 0;

    public static CouponTerms From(BillingCoupon coupon) => new(
        coupon.Code,
        coupon.DiscountType,
        coupon.DiscountValue,
        coupon.Currency,
        coupon.Status,
        coupon.StartsAt,
        coupon.EndsAt,
        coupon.UsageLimitTotal,
        coupon.UsageLimitPerUser,
        coupon.MinimumSubtotal,
        JsonSupport.Deserialize<List<string>>(coupon.ApplicablePlanCodesJson, []),
        JsonSupport.Deserialize<List<string>>(coupon.ApplicableAddOnCodesJson, []),
        string.IsNullOrWhiteSpace(coupon.CouponVariant) ? "percent_off" : coupon.CouponVariant);
}

/// <summary>One basket line a code may price: <c>Kind</c> is <c>plan</c> or <c>addon</c>, <c>ListAmount</c> the line total before any code.</summary>
public sealed record CouponPriceLine(string Kind, string Code, string Name, int Quantity, decimal ListAmount);

/// <summary>What a code does to one line.</summary>
public sealed record CouponLinePrice(
    string Kind,
    string Code,
    string Name,
    int Quantity,
    bool Eligible,
    decimal ListAmount,
    decimal Discount,
    decimal PayableAmount);

/// <summary>The priced basket. The total discount is exactly the sum of the line discounts, so every figure on screen adds up.</summary>
public sealed record CouponPriceResult(IReadOnlyList<CouponLinePrice> Lines, decimal Subtotal, decimal Discount, decimal Total)
{
    public IReadOnlyList<string> EligibleCodes => Lines.Where(line => line.Eligible).Select(line => line.Code).ToList();

    public IReadOnlyList<string> IneligibleNames => Lines.Where(line => !line.Eligible).Select(line => line.Name).ToList();
}

/// <summary>
/// The one set of campaign rules (owner handover 2 Nov 2026, sections 09 and 10). Pure functions with no database access, so the
/// quote, the admin preview and the reports all read the same truth. Money is decimal GBP rounded half away from zero to two places,
/// per line; the order total is the sum of its lines.
/// </summary>
public static class CouponRules
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>The status a buyer and an admin see right now (the clock and the usage count decide Scheduled, Expired and Exhausted).</summary>
    public static string EffectiveStatus(CouponTerms terms, int redemptionCount, DateTimeOffset now)
    {
        switch (terms.Status)
        {
            case BillingCouponStatus.Draft:
                return CouponStatusNames.Draft;
            case BillingCouponStatus.Archived:
                return CouponStatusNames.Archived;
            case BillingCouponStatus.Paused:
            case BillingCouponStatus.Inactive:
                return CouponStatusNames.Paused;
            case BillingCouponStatus.Expired:
                return CouponStatusNames.Expired;
            case BillingCouponStatus.Exhausted:
                return CouponStatusNames.Exhausted;
        }

        // Active and Scheduled behave the same: the schedule decides.
        if (terms.EndsAt is { } end && end <= now) return CouponStatusNames.Expired;
        if (terms.StartsAt is { } start && start > now) return CouponStatusNames.Scheduled;
        if (terms.UsageLimitTotal is { } limit && redemptionCount >= limit) return CouponStatusNames.Exhausted;
        return CouponStatusNames.Active;
    }

    /// <summary>
    /// Null when the code may start a NEW redemption right now (enabled, inside its schedule); otherwise the precise reason.
    /// Times are quoted in UK time because that is how an admin entered them.
    /// </summary>
    public static CouponRejection? CheckWindow(CouponTerms terms, DateTimeOffset now)
    {
        switch (terms.Status)
        {
            case BillingCouponStatus.Draft:
            case BillingCouponStatus.Archived:
                return new CouponRejection(
                    "coupon_inactive",
                    "This code is not active.",
                    "inactive",
                    "Check the code and try again.");
            case BillingCouponStatus.Paused:
            case BillingCouponStatus.Inactive:
                return new CouponRejection(
                    "coupon_paused",
                    "This code is paused right now, so it cannot be used yet.",
                    "paused",
                    "Try again later or contact us for help.");
            case BillingCouponStatus.Expired:
                return new CouponRejection(
                    "coupon_expired",
                    terms.EndsAt is { } stoppedAt
                        ? $"This code ended on {LondonTime.Format(stoppedAt)} (UK time)."
                        : "This code has ended.",
                    "expired",
                    "Use a code that is still valid.");
            case BillingCouponStatus.Exhausted:
                return new CouponRejection(
                    "coupon_exhausted",
                    "This code has reached its usage limit.",
                    "usage_limit",
                    "Choose a different code.");
        }

        if (terms.StartsAt is { } start && start > now)
        {
            return new CouponRejection(
                "coupon_not_started",
                $"This code starts on {LondonTime.Format(start)} (UK time).",
                "not_started",
                "Come back once the start time has passed.");
        }

        if (terms.EndsAt is { } end && end <= now)
        {
            return new CouponRejection(
                "coupon_expired",
                $"This code ended on {LondonTime.Format(end)} (UK time).",
                "expired",
                "Use a code that is still valid.");
        }

        return null;
    }

    /// <summary>True when this line is covered by the campaign: everything when it applies to ALL, otherwise only a selected product of the same kind.</summary>
    public static bool IsEligible(CouponTerms terms, string kind, string code)
    {
        if (terms.AppliesToAll) return true;
        var list = string.Equals(kind, "plan", StringComparison.OrdinalIgnoreCase) ? terms.PlanCodes : terms.AddOnCodes;
        var wanted = (code ?? string.Empty).Trim();
        return list.Any(entry => string.Equals((entry ?? string.Empty).Trim(), wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Prices a basket. Only eligible lines are touched. Percentage: each eligible line is reduced by that share. Fixed amount: one
    /// amount off the eligible lines together, shared across them in proportion (never more than they cost). Final price: each eligible
    /// product's unit price becomes the configured price (only ever lowered). No line can go below zero.
    /// </summary>
    public static CouponPriceResult Price(CouponTerms terms, IReadOnlyList<CouponPriceLine> lines)
    {
        var count = lines.Count;
        var eligible = new bool[count];
        for (var i = 0; i < count; i++)
        {
            eligible[i] = IsEligible(terms, lines[i].Kind, lines[i].Code);
        }

        var discounts = new decimal[count];
        var variantOnly = terms.CouponVariant is "trial_extension_days" or "free_months";
        if (!variantOnly)
        {
            switch (terms.DiscountType)
            {
                case BillingDiscountType.Percentage:
                    {
                        var rate = Math.Clamp(terms.DiscountValue, 0m, 100m);
                        for (var i = 0; i < count; i++)
                        {
                            if (!eligible[i]) continue;
                            discounts[i] = Math.Min(lines[i].ListAmount, Round(lines[i].ListAmount * rate / 100m));
                        }

                        break;
                    }
                case BillingDiscountType.FixedAmount:
                    {
                        var eligibleTotal = 0m;
                        for (var i = 0; i < count; i++)
                        {
                            if (eligible[i]) eligibleTotal += lines[i].ListAmount;
                        }

                        var totalOff = Math.Min(Round(Math.Max(0m, terms.DiscountValue)), eligibleTotal);
                        if (totalOff > 0m && eligibleTotal > 0m)
                        {
                            var remaining = totalOff;
                            var lastEligible = Array.FindLastIndex(eligible, flag => flag);
                            for (var i = 0; i < count; i++)
                            {
                                if (!eligible[i]) continue;
                                var share = i == lastEligible
                                    ? remaining
                                    : Round(totalOff * lines[i].ListAmount / eligibleTotal);
                                share = Math.Min(Math.Min(share, remaining), lines[i].ListAmount);
                                discounts[i] = share;
                                remaining -= share;
                            }
                        }

                        break;
                    }
                case BillingDiscountType.FinalPrice:
                    {
                        var target = Round(Math.Max(0m, terms.DiscountValue));
                        for (var i = 0; i < count; i++)
                        {
                            if (!eligible[i]) continue;
                            var quantity = Math.Max(1, lines[i].Quantity);
                            var unit = Round(lines[i].ListAmount / quantity);
                            if (target >= unit) continue; // a final price never raises what the buyer pays
                            var newLine = Round(target * quantity);
                            discounts[i] = Math.Max(0m, lines[i].ListAmount - newLine);
                        }

                        break;
                    }
            }
        }

        var priced = new List<CouponLinePrice>(count);
        var subtotal = 0m;
        var discount = 0m;
        for (var i = 0; i < count; i++)
        {
            var line = lines[i];
            priced.Add(new CouponLinePrice(
                line.Kind,
                line.Code,
                line.Name,
                line.Quantity,
                eligible[i],
                line.ListAmount,
                discounts[i],
                Round(line.ListAmount - discounts[i])));
            subtotal += line.ListAmount;
            discount += discounts[i];
        }

        subtotal = Round(subtotal);
        discount = Round(discount);
        return new CouponPriceResult(priced, subtotal, discount, Math.Max(0m, Round(subtotal - discount)));
    }

    /// <summary>The wire name of a discount mode (<c>percentage</c>, <c>fixed</c>, <c>final_price</c>).</summary>
    public static string ModeName(BillingDiscountType type) => type switch
    {
        BillingDiscountType.FixedAmount => "fixed",
        BillingDiscountType.FinalPrice => "final_price",
        _ => "percentage",
    };

    /// <summary>A short readable description of the offer, e.g. <c>20% off</c>, <c>GBP 15.00 off</c>, <c>final price GBP 72.00</c>.</summary>
    public static string DescribeOffer(CouponTerms terms) => terms.DiscountType switch
    {
        BillingDiscountType.FixedAmount => $"{terms.Currency} {terms.DiscountValue:0.00} off",
        BillingDiscountType.FinalPrice => $"final price {terms.Currency} {terms.DiscountValue:0.00}",
        _ => $"{terms.DiscountValue:0.##}% off",
    };
}

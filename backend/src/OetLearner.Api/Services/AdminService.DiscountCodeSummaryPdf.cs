using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Marketing;

namespace OetLearner.Api.Services;

// ════════════════════════════════════════════════════════════════════════════
//  Discount code campaign summary PDF (owner handover 2 Nov 2026, Part C). The figures come from the same report loader, summary and
//  failed-attempts counts as the on-screen report and the CSV/Excel export, so the three can never disagree; this file only words the
//  campaign's own terms and hands the model to DiscountCampaignSummaryPdf.
// ════════════════════════════════════════════════════════════════════════════
public partial class AdminService
{
    /// <summary>The most selected products the summary names; the rest are counted ("and N more").</summary>
    private const int DiscountSummaryProductLimit = 30;

    /// <summary>One campaign's summary as a PDF. The filters are the report's (dates, status, product, profession, payment method, search); a campaign is required.</summary>
    public async Task<(byte[] Bytes, string ContentType, string FileName)> ExportDiscountCampaignSummaryPdfAsync(
        DiscountReportFilter filter,
        string adminName,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filter.CouponId))
        {
            throw ApiException.Validation(
                "discount_code_required",
                "Choose one discount code for the PDF summary.",
                [new ApiFieldError("couponId", "required", "Open a campaign and download its summary from the Report tab.")]);
        }

        var (rows, truncated, maxRows, campaign) = await LoadDiscountReportAsync(filter, ct);
        if (campaign is null)
        {
            throw ApiException.NotFound("billing_coupon_not_found", "Discount code not found.");
        }

        var summary = SummariseDiscountReport(rows);
        var failedAttempts = await LoadDiscountFailedAttemptsAsync(filter, campaign, ct);
        var terms = CouponTerms.From(campaign);
        var now = DateTimeOffset.UtcNow;
        var products = await ListDiscountSummaryProductsAsync(terms, ct);

        var model = new DiscountCampaignSummaryModel(
            Code: campaign.Code,
            Name: campaign.Name,
            Mode: terms.DiscountType switch
            {
                BillingDiscountType.FixedAmount => $"{terms.Currency} amount off",
                BillingDiscountType.FinalPrice => "Set a final price",
                _ => "Percentage off",
            },
            Offer: CouponRules.DescribeOffer(terms),
            Status: DiscountStatusLabel(CouponRules.EffectiveStatus(terms, campaign.RedemptionCount, now)),
            ProductScope: terms.AppliesToAll
                ? "All products"
                : $"Selected products only ({terms.PlanCodes.Count + terms.AddOnCodes.Count})",
            Products: products.Shown,
            ProductsNotShown: products.NotShown,
            Starts: campaign.StartsAt is { } startsAt ? LondonTime.Format(startsAt) : "No start date (live as soon as it is published)",
            Ends: campaign.EndsAt is { } endsAt ? LondonTime.Format(endsAt) : "No end date",
            Uses: campaign.UsageLimitTotal is { } totalLimit
                ? $"{campaign.RedemptionCount} so far (paid and reserved) of {totalLimit} allowed"
                : $"{campaign.RedemptionCount} so far (paid and reserved); no total limit",
            PerCandidate: campaign.UsageLimitPerUser is { } perUser ? $"{perUser} per candidate" : "No limit",
            MinimumOrder: campaign.MinimumSubtotal is { } minimum ? $"{terms.Currency} {minimum.ToString("0.00", CultureInfo.InvariantCulture)}" : "None",
            DateRange: DescribeDiscountReportDates(filter),
            Filters: DescribeDiscountFilter(filter, campaign),
            Truncated: truncated,
            MaxRows: maxRows,
            Summary: summary,
            Failed: failedAttempts,
            GeneratedAt: LondonTime.Format(now),
            GeneratedBy: string.IsNullOrWhiteSpace(adminName) ? "an administrator" : adminName);

        var slug = MarketingExportWriter.Slug(campaign.Code);
        var stamp = LondonTime.ToLondon(now).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        return (DiscountCampaignSummaryPdf.Build(model), "application/pdf", $"discount-code-{slug}-summary-{stamp}.pdf");
    }

    /// <summary>The plain name of a campaign status (the same wording as the admin screens).</summary>
    private static string DiscountStatusLabel(string status) => status switch
    {
        CouponStatusNames.Draft => "Draft",
        CouponStatusNames.Scheduled => "Scheduled",
        CouponStatusNames.Active => "Active",
        CouponStatusNames.Paused => "Paused",
        CouponStatusNames.Expired => "Ended",
        CouponStatusNames.Exhausted => "Used up",
        CouponStatusNames.Archived => "Archived",
        _ => status,
    };

    /// <summary>The report's date range in words: UK calendar days, both included.</summary>
    private static string DescribeDiscountReportDates(DiscountReportFilter filter)
    {
        static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return (filter.From, filter.To) switch
        {
            ({ } firstDay, { } lastDay) => $"{Day(firstDay)} to {Day(lastDay)} (UK calendar days, both included)",
            ({ } firstDay, null) => $"From {Day(firstDay)} (UK calendar day) onwards",
            (null, { } lastDay) => $"Up to and including {Day(lastDay)} (UK calendar day)",
            _ => "All dates",
        };
    }

    /// <summary>The selected products of a campaign by name (code in brackets), capped so the summary stays within two pages.</summary>
    private async Task<(IReadOnlyList<string> Shown, int NotShown)> ListDiscountSummaryProductsAsync(CouponTerms terms, CancellationToken ct)
    {
        if (terms.AppliesToAll) return (Array.Empty<string>(), 0);

        var plans = await db.BillingPlans.AsNoTracking().Select(plan => new { plan.Code, plan.Name }).ToListAsync(ct);
        var addOns = await db.BillingAddOns.AsNoTracking().Select(addOn => new { addOn.Code, addOn.Name }).ToListAsync(ct);

        var names = new List<string>();
        foreach (var code in terms.PlanCodes)
        {
            var wanted = (code ?? string.Empty).Trim();
            var plan = plans.FirstOrDefault(item => string.Equals(item.Code, wanted, StringComparison.OrdinalIgnoreCase));
            names.Add(plan is null ? wanted : $"{plan.Name} ({plan.Code})");
        }

        foreach (var code in terms.AddOnCodes)
        {
            var wanted = (code ?? string.Empty).Trim();
            var addOn = addOns.FirstOrDefault(item => string.Equals(item.Code, wanted, StringComparison.OrdinalIgnoreCase));
            names.Add(addOn is null ? wanted : $"{addOn.Name} ({addOn.Code})");
        }

        return (names.Take(DiscountSummaryProductLimit).ToList(), Math.Max(0, names.Count - DiscountSummaryProductLimit));
    }
}

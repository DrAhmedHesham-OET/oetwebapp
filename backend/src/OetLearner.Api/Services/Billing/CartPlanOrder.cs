using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// One order may hold several independent course packages (owner brief 14 Nov 2026, "multiple packages in one order").
/// The quote's first plan is the primary one (<c>BillingQuote.PlanCode</c>, <c>BillingQuote.SubscriptionId</c>); every further
/// plan keeps its OWN subscription, created at completion under an id derived from the quote, so a replay finds the same row
/// and the approval / refund / replacement paths can recognise the whole order without a new table.
/// </summary>
public static class CartPlanOrder
{
    private const string ExtraPrefix = "subx";

    /// <summary>The subscription id of the order's <paramref name="position"/>-th extra plan (1-based). Quote ids are 38 characters, so this stays inside the 64-character column.</summary>
    public static string ExtraSubscriptionId(string quoteId, int position) => $"{ExtraPrefix}{position}-{quoteId}";

    /// <summary>The quote an extra-plan subscription id belongs to, or null for any other subscription id.</summary>
    public static string? QuoteIdOfExtra(string? subscriptionId)
    {
        if (string.IsNullOrEmpty(subscriptionId) || !subscriptionId.StartsWith(ExtraPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var dash = subscriptionId.IndexOf('-');
        return dash > 0 && dash < subscriptionId.Length - 1 ? subscriptionId[(dash + 1)..] : null;
    }

    public static bool IsExtraOf(string? subscriptionId, string quoteId)
        => string.Equals(QuoteIdOfExtra(subscriptionId), quoteId, StringComparison.Ordinal);

    /// <summary>
    /// Every subscription id of the order <paramref name="subscription"/> belongs to (its primary plan and any extra plans),
    /// so a "this purchase replaces the learner's earlier packages" step never cancels the packages bought in the same order.
    /// Empty when the subscription is not part of a saved quote.
    /// </summary>
    internal static async Task<HashSet<string>> OrderSubscriptionIdsAsync(
        LearnerDbContext db, Subscription subscription, CancellationToken ct)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var quoteId = QuoteIdOfExtra(subscription.Id);
        var quote = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.UserId == subscription.UserId && (q.Id == quoteId || q.SubscriptionId == subscription.Id))
            .OrderByDescending(q => q.Status == BillingQuoteStatus.Completed)
            .ThenByDescending(q => q.CreatedAt)
            .Select(q => new { q.Id, q.SubscriptionId })
            .FirstOrDefaultAsync(ct);
        if (quote is null)
        {
            return ids;
        }

        if (!string.IsNullOrWhiteSpace(quote.SubscriptionId))
        {
            ids.Add(quote.SubscriptionId);
        }

        var suffix = "-" + quote.Id;
        var extras = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == subscription.UserId && s.Id.StartsWith(ExtraPrefix) && s.Id.EndsWith(suffix))
            .Select(s => s.Id)
            .ToListAsync(ct);
        ids.UnionWith(extras);
        return ids;
    }

    /// <summary>The ids of the extra-plan subscriptions an order created (empty for an ordinary order).</summary>
    internal static async Task<List<string>> ExtraSubscriptionIdsAsync(
        LearnerDbContext db, string userId, string quoteId, CancellationToken ct)
    {
        var suffix = "-" + quoteId;
        return await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && s.Id.StartsWith(ExtraPrefix) && s.Id.EndsWith(suffix))
            .Select(s => s.Id)
            .ToListAsync(ct);
    }

}

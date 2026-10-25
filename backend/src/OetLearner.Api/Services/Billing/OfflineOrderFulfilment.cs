using System.Text.Json;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Fulfils an admin-approved offline payment (InstaPay, Vodafone Cash, an Egyptian bank, a UK transfer)
/// through the SAME completion an online gateway payment uses, so an order paid offline grants exactly
/// what the same order paid by card grants - add-on lines, AI package credits, access dates, invoice and
/// notifications - and nothing else.
///
/// Implemented by <c>LearnerService</c> (which owns that completion). It is resolved lazily from the
/// service provider at approval time because <c>LearnerService</c> already depends on
/// <see cref="IManualPaymentService"/>; a constructor dependency would be a cycle.
/// </summary>
public interface IOfflineOrderFulfilment
{
    /// <summary>
    /// Runs the shared completion for a COMPLETED manual <see cref="PaymentTransaction"/> bound to its
    /// quote. Idempotent: a quote that is already Completed is left alone, so a replayed approval never
    /// double-grants. The caller owns the surrounding database transaction and the final SaveChanges.
    /// </summary>
    Task FulfillApprovedOfflineOrderAsync(PaymentTransaction completedManualTransaction, CancellationToken ct);
}

/// <summary>
/// Pure rules about which saved quotes contain AI / practice / mock package lines (Products 30-47,
/// add-on codes <c>pkg_*</c>). Owner directive 2026-10-25: these are payable by EVERY enabled route
/// (global gateways, Pay inside Egypt, UK bank transfer). An online payment grants instantly; an
/// offline payment grants when an admin approves it, through <see cref="IOfflineOrderFulfilment"/>.
/// </summary>
public static class AiPackageOrderPolicy
{
    public const string AddOnPrefix = "pkg_";

    public static bool IsAiPackageCode(string? code)
        => !string.IsNullOrWhiteSpace(code) && code.StartsWith(AddOnPrefix, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> AddOnCodes(string? addOnCodesJson)
    {
        if (string.IsNullOrWhiteSpace(addOnCodesJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(addOnCodesJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>True when the quote carries at least one AI package add-on line.</summary>
    public static bool HasAiPackageLines(BillingQuote? quote)
        => quote is not null && AddOnCodes(quote.AddOnCodesJson).Any(IsAiPackageCode);

    /// <summary>
    /// True when the saved quote has a plan line. The quote's own PlanCode cannot answer this: an
    /// add-on-only purchase records the learner's CURRENT plan there, so the line items are the truth.
    /// </summary>
    public static bool HasPlanLine(string? snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(snapshotJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, "items", StringComparison.OrdinalIgnoreCase)
                    || property.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    foreach (var field in item.EnumerateObject())
                    {
                        if (string.Equals(field.Name, "kind", StringComparison.OrdinalIgnoreCase)
                            && field.Value.ValueKind == JsonValueKind.String
                            && string.Equals(field.Value.GetString(), "plan", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable snapshot is treated as "no plan line": the caller then fails closed on the quote.
        }

        return false;
    }
}

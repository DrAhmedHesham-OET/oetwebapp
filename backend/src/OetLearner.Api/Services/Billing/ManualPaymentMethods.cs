namespace OetLearner.Api.Services.Billing;

/// <summary>
/// What a manual receipt may be filed against (owner QA 2 Dec 2026). A receipt is proof of a bank, wallet or handle transfer; an
/// automatic gateway (Whop, Fawaterak, Stripe, PayPal) confirms its own payments and never takes a screenshot, so it is never a
/// manual method: not on the receipt form, not on the server, whatever the configuration table holds.
/// </summary>
public static class ManualPaymentMethods
{
    private static readonly string[] AutomaticGatewayMarkers = ["whop", "fawaterak", "stripe", "paypal"];

    public static bool IsAutomaticGateway(string? methodKey)
        => !string.IsNullOrWhiteSpace(methodKey)
            && AutomaticGatewayMarkers.Any(marker => methodKey.Contains(marker, StringComparison.OrdinalIgnoreCase));
}

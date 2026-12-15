namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Invoice PDF identity wording (owner brief 23 Nov 2026, invoice company identity). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    /// <summary>The platform line printed under "Thank you for purchasing" on every invoice PDF. Matches the public website footer.</summary>
    public const string InvoiceFooterLineDefault =
        "OET with Dr Ahmed Hesham is a digital education platform supported by ProHealth Digital LLC, Wyoming, USA.";

    public static readonly Tunable<string> BillingInvoiceFooterLine = Text(
        "billing.invoice_footer_line", AreaBilling, "Invoice footer wording",
        "The platform line printed under 'Thank you for purchasing' on every invoice PDF. Invoices are drawn from their stored record each time they are downloaded, so a change here shows on new and old invoices at once and never alters the number, date, buyer, items, prices or status. Blank returns to the default wording that matches the public website footer. Do not add an address or call it the legal issuer unless finance has confirmed that.",
        InvoiceFooterLineDefault);
}

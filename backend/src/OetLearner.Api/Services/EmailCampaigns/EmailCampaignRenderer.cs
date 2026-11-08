using System.Net;
using System.Text;

namespace OetLearner.Api.Services.EmailCampaigns;

/// <summary>
/// Everything a recipient sees, frozen into a send round when it is approved. Stored as JSON on the round, so a later edit of the
/// campaign never changes a round already approved. No field is specific to any season, offer or coupon.
/// </summary>
public sealed record EmailCampaignContent(
    string CampaignId,
    string CampaignName,
    string Subject,
    string? Preheader,
    string? Headline,
    string BodyMarkup,
    string? ImageFile,
    string? ImageAltText,
    string? CtaLabel,
    string? DestinationUrl,
    string? CouponId,
    string? CouponCode,
    string? CouponSummary,
    string? TermsText);

/// <summary>The per-message values that are not part of the frozen content.</summary>
public sealed record EmailCampaignRenderContext(
    string BrandName,
    string SupportEmail,
    string? FooterCredit,
    string? ImageUrl,
    string? ButtonUrl,
    string UnsubscribeUrl,
    bool IsTest);

public sealed record EmailCampaignRendered(string Subject, string Html, string Text, IReadOnlyList<string> Sections);

/// <summary>
/// The one original OET With Dr Hesham campaign layout: a branded header, an optional poster, an optional headline, the owner's
/// message, an optional coupon box, an optional single button, optional terms, and a footer with support and unsubscribe. Every
/// optional part disappears cleanly when its field is empty: no empty code box, no dead button.
/// </summary>
public static class EmailCampaignRenderer
{
    private const string Ink = EmailCampaignMarkup.Ink;
    private const string Purple = "#7c3aed";
    private const string Gold = "#d4a24c";

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    public static EmailCampaignRendered Render(EmailCampaignContent content, EmailCampaignRenderContext context)
    {
        var sections = new List<string> { "Header", "Message" };
        var hasPoster = !string.IsNullOrWhiteSpace(context.ImageUrl);
        var hasHeadline = !string.IsNullOrWhiteSpace(content.Headline);
        var hasButton = !string.IsNullOrWhiteSpace(content.CtaLabel) && !string.IsNullOrWhiteSpace(context.ButtonUrl);
        var hasCoupon = !string.IsNullOrWhiteSpace(content.CouponCode);
        var hasTerms = !string.IsNullOrWhiteSpace(content.TermsText);
        var hasPreheader = !string.IsNullOrWhiteSpace(content.Preheader);
        var hasCredit = !string.IsNullOrWhiteSpace(context.FooterCredit);
        if (hasPoster) sections.Add("Poster");
        if (hasHeadline) sections.Add("Headline");
        if (hasCoupon) sections.Add("Coupon");
        if (hasButton) sections.Add("Button");
        if (hasTerms) sections.Add("Terms");
        sections.Add("Support and unsubscribe");

        var subject = context.IsTest ? $"[TEST] {content.Subject}" : content.Subject;
        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\" />")
            .Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\" />")
            .Append("<meta name=\"color-scheme\" content=\"light\" /><meta name=\"supported-color-schemes\" content=\"light\" />")
            .Append("<title>").Append(E(subject)).Append("</title></head>")
            .Append("<body style=\"margin:0;padding:0;background:#eef1f7;font-family:Arial,Helvetica,sans-serif;color:").Append(Ink).Append(";\">");

        if (hasPreheader)
        {
            // Hidden inbox preview text; the trailing characters stop the client pulling in body text after it.
            html.Append("<div style=\"display:none;max-height:0;overflow:hidden;opacity:0;color:transparent;font-size:1px;line-height:1px;\">")
                .Append(E(content.Preheader)).Append(string.Concat(Enumerable.Repeat("&#847;&zwnj;&nbsp;", 24))).Append("</div>");
        }

        html.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"background:#eef1f7;padding:24px 12px;\"><tr><td align=\"center\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:600px;background:#ffffff;border-radius:16px;overflow:hidden;border:1px solid #dfe4ef;\">")
            .Append("<tr><td style=\"height:6px;background:#7c3aed;background:linear-gradient(90deg,#0f1b3d,#7c3aed,#d4a24c);font-size:0;line-height:0;\">&nbsp;</td></tr>");

        if (context.IsTest)
        {
            html.Append("<tr><td style=\"padding:10px 28px;background:#fff7e0;color:#7a5a00;font-size:12px;font-weight:700;\">TEST EMAIL - sent to you only. Candidates have not received it.</td></tr>");
        }

        html.Append("<tr><td style=\"padding:22px 28px 14px;\"><table role=\"presentation\" cellspacing=\"0\" cellpadding=\"0\"><tr>")
            .Append("<td style=\"width:40px;height:40px;background:").Append(Purple).Append(";border-radius:10px;color:#ffffff;font-weight:700;font-size:18px;text-align:center;\">O</td>")
            .Append("<td style=\"padding-left:12px;\"><div style=\"font-weight:700;font-size:14px;letter-spacing:.12em;text-transform:uppercase;color:").Append(Ink).Append(";\">")
            .Append(E(context.BrandName)).Append("</div></td></tr></table></td></tr>");

        if (hasPoster)
        {
            var image = $"<img src=\"{E(context.ImageUrl)}\" alt=\"{E(content.ImageAltText)}\" width=\"600\" style=\"display:block;width:100%;max-width:600px;height:auto;border:0;outline:none;text-decoration:none;\" />";
            html.Append("<tr><td style=\"padding:0;\">")
                .Append(hasButton ? $"<a href=\"{E(context.ButtonUrl)}\" style=\"text-decoration:none;\">{image}</a>" : image)
                .Append("</td></tr>");
        }

        html.Append("<tr><td style=\"padding:22px 28px 6px;\">");
        if (hasHeadline)
        {
            html.Append("<h1 style=\"font-size:27px;line-height:1.25;margin:0 0 16px;color:").Append(Ink).Append(";\">").Append(E(content.Headline)).Append("</h1>");
        }

        html.Append(EmailCampaignMarkup.ToHtml(content.BodyMarkup));

        if (hasCoupon)
        {
            html.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"background:#f5f2ff;border:1px solid #e4dcff;border-radius:12px;margin:6px 0 18px;\"><tr><td align=\"center\" style=\"padding:16px 18px;\">")
                .Append("<div style=\"font-size:11px;font-weight:700;letter-spacing:.1em;text-transform:uppercase;color:#5b3aa8;margin:0 0 8px;\">Your code</div>")
                .Append("<div style=\"display:inline-block;border:2px dashed ").Append(Gold).Append(";border-radius:8px;padding:8px 18px;font-family:'Courier New',Courier,monospace;font-size:22px;font-weight:700;letter-spacing:.08em;color:").Append(Ink).Append(";\">")
                .Append(E(content.CouponCode)).Append("</div>");
            if (!string.IsNullOrWhiteSpace(content.CouponSummary))
            {
                html.Append("<div style=\"font-size:14px;line-height:1.5;color:#44506b;margin:10px 0 0;\">").Append(E(content.CouponSummary)).Append("</div>");
            }

            html.Append("</td></tr></table>");
        }

        if (hasButton)
        {
            html.Append("<p style=\"text-align:center;margin:8px 0 18px;\"><a href=\"").Append(E(context.ButtonUrl))
                .Append("\" style=\"display:inline-block;padding:14px 30px;background:").Append(Purple)
                .Append(";color:#ffffff;text-decoration:none;border-radius:10px;font-weight:700;font-size:16px;\">").Append(E(content.CtaLabel)).Append("</a></p>");
        }

        if (hasTerms)
        {
            html.Append("<p style=\"font-size:12px;line-height:1.5;color:#64708a;margin:0 0 16px;\">").Append(E(content.TermsText)).Append("</p>");
        }

        html.Append("</td></tr>")
            .Append("<tr><td style=\"padding:18px 28px 24px;border-top:1px solid #e6eaf3;background:#fafbfd;\">")
            .Append("<p style=\"font-size:12px;line-height:1.6;color:#64708a;margin:0 0 8px;\">You are receiving this email because you have an account with ").Append(E(context.BrandName)).Append(".</p>")
            .Append("<p style=\"font-size:12px;line-height:1.6;color:#64708a;margin:0;\">Support: <a href=\"mailto:").Append(E(context.SupportEmail)).Append("\" style=\"color:").Append(EmailCampaignMarkup.Accent).Append(";\">")
            .Append(E(context.SupportEmail)).Append("</a> &nbsp;|&nbsp; <a href=\"").Append(E(context.UnsubscribeUrl)).Append("\" style=\"color:").Append(EmailCampaignMarkup.Accent).Append(";\">Unsubscribe</a></p>");
        if (hasCredit)
        {
            html.Append("<p style=\"font-size:11px;line-height:1.5;color:#8a93a8;margin:10px 0 0;\">").Append(E(context.FooterCredit)).Append("</p>");
        }

        html.Append("</td></tr></table></td></tr></table></body></html>");

        var text = new StringBuilder();
        if (context.IsTest) text.Append("TEST EMAIL - sent to you only. Candidates have not received it.\n\n");
        text.Append(context.BrandName.ToUpperInvariant()).Append("\n\n");
        if (hasHeadline) text.Append(content.Headline!.Trim()).Append("\n\n");
        text.Append(EmailCampaignMarkup.ToText(content.BodyMarkup)).Append("\n\n");
        if (hasCoupon)
        {
            text.Append("Your code: ").Append(content.CouponCode!.Trim()).Append('\n');
            if (!string.IsNullOrWhiteSpace(content.CouponSummary)) text.Append(content.CouponSummary.Trim()).Append('\n');
            text.Append('\n');
        }

        if (hasButton) text.Append(content.CtaLabel!.Trim()).Append(": ").Append(context.ButtonUrl).Append("\n\n");
        if (hasTerms) text.Append(content.TermsText!.Trim()).Append("\n\n");
        text.Append("--\nSupport: ").Append(context.SupportEmail).Append("\nUnsubscribe: ").Append(context.UnsubscribeUrl).Append('\n');
        if (hasCredit) text.Append(context.FooterCredit!.Trim()).Append('\n');

        return new EmailCampaignRendered(subject, html.ToString(), text.ToString(), sections);
    }
}

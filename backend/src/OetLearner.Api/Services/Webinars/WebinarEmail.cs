using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Serialization;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.EmailCampaigns;
using IcalCalendar = Ical.Net.Calendar;

namespace OetLearner.Api.Services.Webinars;

/// <summary>One rendered webinar email.</summary>
public sealed record WebinarRenderedEmail(string Subject, string Html, string Text);

/// <summary>
/// Webinar email templates: {{variable}} substitution and the branded transactional layout (header, state banner, the owner's
/// message, a "when" box with explicit time zone and conversions, a prominent Join button, support footer). The owner's text goes
/// through the same safe markup as campaign emails, so it can never carry raw HTML.
/// </summary>
public static partial class WebinarEmail
{
    /// <summary>Variables an admin may use. URL-type variables become clickable links in the message.</summary>
    public static readonly IReadOnlyList<string> Variables =
    [
        "first_name", "last_name", "webinar_title", "presenter", "webinar_date", "webinar_time", "timezone", "duration",
        "join_url", "support_email", "calendar_url", "account_url", "recording_url", "starts_in", "previous_time", "admin_message",
    ];

    private static readonly HashSet<string> UrlVariables = new(StringComparer.Ordinal) { "join_url", "calendar_url", "account_url", "recording_url" };

    [GeneratedRegex(@"\{\{\s*([a-z_]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex VariablePattern();

    public static bool ContainsVariable(string? template, string name)
        => !string.IsNullOrEmpty(template) && VariablePattern().Matches(template).Any(m => m.Groups[1].Value == name);

    public static IReadOnlyList<string> UnknownVariables(string? template)
        => string.IsNullOrEmpty(template)
            ? []
            : VariablePattern().Matches(template).Select(m => m.Groups[1].Value).Where(v => !Variables.Contains(v)).Distinct().ToList();

    /// <summary>Plain substitution for the subject and preview text.</summary>
    public static string ApplyPlain(string? template, IReadOnlyDictionary<string, string> values)
        => VariablePattern().Replace(template ?? string.Empty, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : string.Empty).Trim();

    /// <summary>
    /// Substitution inside the owner's markup: a URL variable already written as a link target ("[label]({{x}})") gets the bare address,
    /// a free-standing one becomes a link showing the address. Empty URL variables leave no dead link.
    /// </summary>
    public static string ApplyMarkup(string? template, IReadOnlyDictionary<string, string> values)
    {
        var text = template ?? string.Empty;
        foreach (var key in UrlVariables)
        {
            values.TryGetValue(key, out var url);
            url ??= string.Empty;
            var asTarget = url.Length == 0 ? "]()" : $"]({url})";
            var standalone = url.Length == 0 ? "(not available)" : url.Length <= 200 ? $"[{url}]({url})" : $"[Open the link]({url})";
            // Evaluators, not replacement strings: an address may contain '$'.
            text = Regex.Replace(text, @"\]\(\s*\{\{\s*" + key + @"\s*\}\}\s*\)", _ => asTarget);
            text = Regex.Replace(text, @"\{\{\s*" + key + @"\s*\}\}", _ => standalone);
        }

        // A link whose target became empty is reduced to its label.
        text = Regex.Replace(text, @"\[([^\[\]]{1,200})\]\(\)", "$1");
        return VariablePattern().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : string.Empty);
    }

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    public static WebinarRenderedEmail Render(
        string subject,
        string? preheader,
        string bodyMarkup,
        string? stateBanner,
        string bannerTone,
        IReadOnlyList<KeyValuePair<string, string>> facts,
        string? ctaLabel,
        string? ctaUrl,
        string brandName,
        string supportEmail,
        bool isTest)
    {
        const string ink = "#0f1b3d";
        const string purple = "#7c3aed";
        var hasButton = !string.IsNullOrWhiteSpace(ctaLabel) && !string.IsNullOrWhiteSpace(ctaUrl);
        var finalSubject = isTest ? $"[TEST] {subject}" : subject;
        var (bannerBg, bannerInk) = bannerTone switch
        {
            "danger" => ("#fdecec", "#9b1c1c"),
            "warning" => ("#fff7e0", "#7a5a00"),
            "info" => ("#eef4ff", "#1d3f91"),
            _ => ("#e9f8ef", "#14633a"),
        };

        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\" />")
            .Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\" />")
            .Append("<meta name=\"color-scheme\" content=\"light\" /><meta name=\"supported-color-schemes\" content=\"light\" />")
            .Append("<title>").Append(E(finalSubject)).Append("</title></head>")
            .Append("<body style=\"margin:0;padding:0;background:#eef1f7;font-family:Arial,Helvetica,sans-serif;color:").Append(ink).Append(";\">");

        if (!string.IsNullOrWhiteSpace(preheader))
        {
            html.Append("<div style=\"display:none;max-height:0;overflow:hidden;opacity:0;color:transparent;font-size:1px;line-height:1px;\">")
                .Append(E(preheader)).Append(string.Concat(Enumerable.Repeat("&#847;&zwnj;&nbsp;", 24))).Append("</div>");
        }

        html.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"background:#eef1f7;padding:24px 12px;\"><tr><td align=\"center\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:600px;background:#ffffff;border-radius:16px;overflow:hidden;border:1px solid #dfe4ef;\">")
            .Append("<tr><td style=\"height:6px;background:#7c3aed;background:linear-gradient(90deg,#0f1b3d,#7c3aed,#d4a24c);font-size:0;line-height:0;\">&nbsp;</td></tr>");

        if (isTest)
        {
            html.Append("<tr><td style=\"padding:10px 28px;background:#fff7e0;color:#7a5a00;font-size:12px;font-weight:700;\">TEST EMAIL - sent to you only, with sample registrant details. No registrant received it.</td></tr>");
        }

        html.Append("<tr><td style=\"padding:22px 28px 10px;\"><table role=\"presentation\" cellspacing=\"0\" cellpadding=\"0\"><tr>")
            .Append("<td style=\"width:40px;height:40px;background:").Append(purple).Append(";border-radius:10px;color:#ffffff;font-weight:700;font-size:18px;text-align:center;\">O</td>")
            .Append("<td style=\"padding-left:12px;\"><div style=\"font-weight:700;font-size:14px;letter-spacing:.12em;text-transform:uppercase;color:").Append(ink).Append(";\">")
            .Append(E(brandName)).Append("</div><div style=\"font-size:12px;color:#64708a;\">Webinars</div></td></tr></table></td></tr>");

        if (!string.IsNullOrWhiteSpace(stateBanner))
        {
            html.Append("<tr><td style=\"padding:6px 28px 0;\"><div style=\"background:").Append(bannerBg).Append(";color:").Append(bannerInk)
                .Append(";border-radius:10px;padding:10px 14px;font-size:14px;font-weight:700;\">").Append(E(stateBanner)).Append("</div></td></tr>");
        }

        html.Append("<tr><td style=\"padding:18px 28px 6px;\">").Append(EmailCampaignMarkup.ToHtml(bodyMarkup));

        if (facts.Count > 0)
        {
            html.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"background:#f5f7fb;border:1px solid #e3e8f2;border-radius:12px;margin:6px 0 18px;\">");
            foreach (var fact in facts)
            {
                html.Append("<tr><td style=\"padding:8px 14px;font-size:12px;font-weight:700;text-transform:uppercase;letter-spacing:.06em;color:#5b6680;width:120px;vertical-align:top;\">")
                    .Append(E(fact.Key)).Append("</td><td style=\"padding:8px 14px;font-size:14px;line-height:1.5;color:").Append(ink).Append(";\">")
                    .Append(E(fact.Value).Replace("\n", "<br />")).Append("</td></tr>");
            }

            html.Append("</table>");
        }

        if (hasButton)
        {
            html.Append("<p style=\"text-align:center;margin:8px 0 10px;\"><a href=\"").Append(E(ctaUrl))
                .Append("\" style=\"display:inline-block;padding:15px 34px;background:").Append(purple)
                .Append(";color:#ffffff;text-decoration:none;border-radius:10px;font-weight:700;font-size:17px;\">").Append(E(ctaLabel)).Append("</a></p>")
                .Append("<p style=\"text-align:center;font-size:12px;line-height:1.5;color:#64708a;margin:0 0 18px;\">This link is personal to you. Please do not share it.</p>");
        }

        html.Append("</td></tr>")
            .Append("<tr><td style=\"padding:18px 28px 24px;border-top:1px solid #e6eaf3;background:#fafbfd;\">")
            .Append("<p style=\"font-size:12px;line-height:1.6;color:#64708a;margin:0 0 6px;\">You are receiving this service email because you registered for a webinar with ")
            .Append(E(brandName)).Append(". It is not a marketing email.</p>")
            .Append("<p style=\"font-size:12px;line-height:1.6;color:#64708a;margin:0;\">Support: <a href=\"mailto:").Append(E(supportEmail))
            .Append("\" style=\"color:").Append(EmailCampaignMarkup.Accent).Append(";\">").Append(E(supportEmail)).Append("</a></p>")
            .Append("</td></tr></table></td></tr></table></body></html>");

        var text = new StringBuilder();
        if (isTest) text.Append("TEST EMAIL - sent to you only, with sample registrant details.\n\n");
        text.Append(brandName.ToUpperInvariant()).Append(" - WEBINARS\n\n");
        if (!string.IsNullOrWhiteSpace(stateBanner)) text.Append(stateBanner).Append("\n\n");
        var bodyText = EmailCampaignMarkup.ToText(bodyMarkup);
        // "[address](address)" reads "address (address)" in plain text: show it once.
        bodyText = Regex.Replace(bodyText, @"(https?://\S+) \(\1\)", "$1");
        text.Append(bodyText).Append("\n\n");
        foreach (var fact in facts) text.Append(fact.Key).Append(": ").Append(fact.Value.Replace("\n", "; ")).Append('\n');
        if (facts.Count > 0) text.Append('\n');
        if (hasButton) text.Append(ctaLabel!.Trim()).Append(": ").Append(ctaUrl).Append("\n(This link is personal to you. Please do not share it.)\n\n");
        text.Append("--\nYou are receiving this service email because you registered for a webinar with ").Append(brandName).Append(".\nSupport: ").Append(supportEmail).Append('\n');

        return new WebinarRenderedEmail(finalSubject, html.ToString(), text.ToString());
    }

    /// <summary>A calendar invitation (.ics). The personal link is included only in the registrant's own copy.</summary>
    public static byte[] BuildIcs(Webinar webinar, string? personalJoinUrl, string? detailsUrl, DateTimeOffset now, bool cancelled = false)
    {
        var calendar = new IcalCalendar();
        var description = new StringBuilder();
        description.Append(WebinarRules.Summary(webinar.DescriptionMarkup, 600)).Append("\n\n");
        if (!string.IsNullOrWhiteSpace(personalJoinUrl)) description.Append("Your personal joining link (do not share): ").Append(personalJoinUrl).Append('\n');
        else description.Append("Use the personal joining link in your confirmation email or your account.\n");
        if (!string.IsNullOrWhiteSpace(detailsUrl)) description.Append("Details: ").Append(detailsUrl).Append('\n');

        var ev = new CalendarEvent
        {
            Uid = $"oet-webinar-{webinar.Id}@oetwithdrhesham.co.uk",
            Summary = webinar.Title,
            Description = description.ToString(),
            Start = new CalDateTime(webinar.StartsAt.UtcDateTime, "UTC"),
            End = new CalDateTime(WebinarRules.EndsAt(webinar).UtcDateTime, "UTC"),
            Location = string.IsNullOrWhiteSpace(personalJoinUrl) ? "Online (Zoom)" : personalJoinUrl,
            DtStamp = new CalDateTime(now.UtcDateTime, "UTC"),
            Sequence = webinar.ScheduleVersion,
        };
        if (cancelled) ev.Status = "CANCELLED";
        calendar.Events.Add(ev);
        calendar.Method = cancelled ? "CANCEL" : "PUBLISH";
        var ics = new CalendarSerializer().SerializeToString(calendar) ?? string.Empty;
        return Encoding.UTF8.GetBytes(ics);
    }
}

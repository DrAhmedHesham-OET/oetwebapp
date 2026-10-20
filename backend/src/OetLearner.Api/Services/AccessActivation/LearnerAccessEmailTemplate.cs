using System.Globalization;
using System.Net;
using System.Text;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AccessActivation;

/// <summary>
/// One activated or changed product as the e-mail shows it. Every value comes from the saved catalogue, the live
/// entitlement or the admin's recorded change - never invented, never hard-coded.
/// </summary>
/// <param name="Changes">For an admin access update: the individual changes, e.g. "Added: Recalls - Listening 2024".</param>
public sealed record LearnerAccessEmailItem(
    string Name,
    string Category,
    string Label,
    string? StartsAt,
    string? ExpiresAt,
    string ActionLabel,
    string ActionPath,
    IReadOnlyList<string>? Changes = null);

/// <summary>
/// The branded access transactional e-mail (briefs of 20 Oct 2026). "Your access is ready" for newly activated access and
/// "Your access has been updated" for every modification (restored, extended, content added or removed, package removed
/// or paused, dates changed). One e-mail lists everything that changed together. The product name, start and expiry are
/// rendered from the activated entitlement; a credits-only package says "practice and assessments"; no expiry line is
/// written when there is no expiry. All links use the base URL resolved by <see cref="AccessConfirmationLinkResolver"/>.
/// </summary>
public static class LearnerAccessEmailTemplate
{
    /// <summary>Recorded in the delivery evidence so a developer can tie a sent message to this template version.</summary>
    public const string TemplateId = "learner-access-granted.v2";

    public const string BrandName = "OET with Dr Ahmed Hesham";

    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    private static bool AllNew(IReadOnlyList<LearnerAccessEmailItem> items)
        => items.All(i => i.Label == LearnerAccessActivationLabels.New);

    public static string BuildSubject(IReadOnlyList<LearnerAccessEmailItem> items)
    {
        var allNew = AllNew(items);
        var lead = items.Count == 1
            ? Clean(items[0].Name)
            : allNew ? $"{items.Count} new items" : $"{items.Count} updates";
        var prefix = allNew ? "Your Access Is Ready" : "Your Access Has Been Updated";
        return $"{prefix} - {lead} | {BrandName}";
    }

    public static string BuildHeadline(IReadOnlyList<LearnerAccessEmailItem> items)
        => AllNew(items) ? "Your new access is ready!" : "Your access has been updated";

    /// <summary>Reads the notification payload (string map) and renders both bodies.</summary>
    public static (string Text, string Html) Render(string payloadJson, string dashboardUrl, Func<string, string> absoluteUrl)
    {
        var payload = JsonSupport.Deserialize(payloadJson, new Dictionary<string, string?>());
        payload.TryGetValue("firstName", out var firstName);
        payload.TryGetValue("itemsJson", out var itemsJson);
        var items = JsonSupport.Deserialize(itemsJson, new List<LearnerAccessEmailItem>());
        if (items.Count == 0)
        {
            payload.TryGetValue("message", out var message);
            var fallback = message ?? "Your access has been activated on your account.";
            return (
                $"{fallback}{Environment.NewLine}{Environment.NewLine}Open my dashboard: {dashboardUrl}",
                $"<html><body style=\"font-family:Arial,Helvetica,sans-serif;\"><p>{WebUtility.HtmlEncode(fallback)}</p><p><a href=\"{WebUtility.HtmlEncode(dashboardUrl)}\">Open my dashboard</a></p></body></html>");
        }

        return (BuildPlainBody(firstName, items, dashboardUrl, absoluteUrl), BuildHtmlBody(firstName, items, dashboardUrl, absoluteUrl));
    }

    private static string Greeting(string? firstName)
        => string.IsNullOrWhiteSpace(firstName) ? "Hello," : $"Hello {firstName.Trim()},";

    private static string IntroPlain(IReadOnlyList<LearnerAccessEmailItem> items)
    {
        if (AllNew(items))
        {
            return items.Count == 1
                ? $"Your access to {Clean(items[0].Name)} has been successfully activated on your {BrandName} account."
                : $"Your access to the following items has been successfully activated on your {BrandName} account.";
        }

        return $"We have updated your access on your {BrandName} account. Here is what has changed.";
    }

    private static string UsageSentence(IReadOnlyList<LearnerAccessEmailItem> items)
    {
        if (!AllNew(items) && items.All(i => i.Label == LearnerAccessActivationLabels.Updated))
        {
            return "You can see everything you currently have access to in your Candidate Dashboard.";
        }

        // Credits-only / assessment access never promises course content.
        var assessmentOnly = items.All(i => i.Category == "assessment");
        return assessmentOnly
            ? "You can now sign in using your registered account and access your newly activated practice and assessments directly from your Candidate Dashboard."
            : "You can now sign in using your registered account and access your newly activated content or assessments directly from your Candidate Dashboard.";
    }

    private static string? FormatDate(string? iso)
        => !string.IsNullOrWhiteSpace(iso)
           && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed.UtcDateTime.ToString("d MMMM yyyy", Uk)
            : null;

    private static string LabelText(string label)
        => label switch
        {
            LearnerAccessActivationLabels.Restored => "Restored",
            LearnerAccessActivationLabels.Extended => "Extended",
            LearnerAccessActivationLabels.Updated => "Updated",
            _ => "Active"
        };

    private static string Clean(string value)
        => value.Replace('\r', ' ').Replace('\n', ' ').Trim();

    public static string BuildPlainBody(string? firstName, IReadOnlyList<LearnerAccessEmailItem> items, string dashboardUrl, Func<string, string> absoluteUrl)
    {
        var lines = new List<string>
        {
            BuildHeadline(items),
            string.Empty,
            Greeting(firstName),
            string.Empty,
            IntroPlain(items),
            string.Empty,
            AllNew(items) ? "Your access details" : "What has changed",
        };

        foreach (var item in items)
        {
            lines.Add($"Item: {Clean(item.Name)}");
            lines.Add($"Status: {LabelText(item.Label)}");
            if (item.Changes is { Count: > 0 })
            {
                foreach (var change in item.Changes)
                {
                    lines.Add($"  - {Clean(change)}");
                }
            }

            var starts = FormatDate(item.StartsAt);
            if (starts is not null)
            {
                lines.Add($"Access begins: {starts}");
            }

            var expires = FormatDate(item.ExpiresAt);
            if (expires is not null)
            {
                lines.Add($"Valid until: {expires}");
            }

            lines.Add($"{item.ActionLabel}: {absoluteUrl(item.ActionPath)}");
            lines.Add(string.Empty);
        }

        lines.Add(UsageSentence(items));
        lines.Add(string.Empty);
        lines.Add($"OPEN MY DASHBOARD - {dashboardUrl}");
        lines.Add(string.Empty);
        lines.Add("If you have more than one active course or package, you can find them together under My Active Courses & Packages.");
        lines.Add(string.Empty);
        lines.Add("Best wishes,");
        lines.Add($"{BrandName} Team");
        return string.Join(Environment.NewLine, lines);
    }

    public static string BuildHtmlBody(string? firstName, IReadOnlyList<LearnerAccessEmailItem> items, string dashboardUrl, Func<string, string> absoluteUrl)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        var allNew = AllNew(items);
        var rows = new StringBuilder();
        foreach (var item in items)
        {
            rows.Append("<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"background:#f5f2ff;border:1px solid #e4dcff;border-radius:12px;margin:0 0 12px;\"><tr><td style=\"padding:16px 18px;\">");
            rows.Append($"<div style=\"font-size:11px;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:#5b3aa8;margin:0 0 8px;\">{(allNew ? "Your access details" : "What has changed")}</div>");
            rows.Append(Row("Item", $"<strong>{E(Clean(item.Name))}</strong>"));
            rows.Append(Row("Status", $"<strong style=\"color:#0a7a52;\">{E(LabelText(item.Label))}</strong>"));
            if (item.Changes is { Count: > 0 })
            {
                rows.Append("<ul style=\"margin:8px 0 0;padding-left:18px;font-size:14px;line-height:1.55;color:#0f1b3d;\">");
                foreach (var change in item.Changes)
                {
                    rows.Append($"<li>{E(Clean(change))}</li>");
                }

                rows.Append("</ul>");
            }

            var starts = FormatDate(item.StartsAt);
            if (starts is not null)
            {
                rows.Append(Row("Access begins", E(starts)));
            }

            var expires = FormatDate(item.ExpiresAt);
            if (expires is not null)
            {
                rows.Append(Row("Valid until", E(expires)));
            }

            rows.Append($"<div style=\"margin-top:10px;\"><a href=\"{E(absoluteUrl(item.ActionPath))}\" style=\"color:#6d28d9;font-weight:700;text-decoration:none;font-size:14px;\">{E(item.ActionLabel)} &rsaquo;</a></div>");
            rows.Append("</td></tr></table>");
        }

        var intro = allNew && items.Count == 1
            ? $"Your access to <strong>{E(Clean(items[0].Name))}</strong> has been successfully activated on your {E(BrandName)} account."
            : E(IntroPlain(items));

        return $$"""
                <html>
                  <body style="margin:0;background:#eef1f7;font-family:Arial,Helvetica,sans-serif;color:#0f1b3d;">
                    <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background:#eef1f7;padding:24px 12px;">
                      <tr><td align="center">
                        <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="max-width:600px;background:#ffffff;border-radius:16px;overflow:hidden;border:1px solid #dfe4ef;">
                          <tr><td style="height:6px;background:linear-gradient(90deg,#0f1b3d,#7c3aed,#d4a24c);font-size:0;line-height:0;">&nbsp;</td></tr>
                          <tr><td style="padding:22px 28px 6px;">
                            <table role="presentation" cellspacing="0" cellpadding="0"><tr>
                              <td style="width:40px;height:40px;background:#7c3aed;border-radius:10px;color:#ffffff;font-weight:700;font-size:18px;text-align:center;">O</td>
                              <td style="padding-left:12px;"><div style="font-weight:700;font-size:15px;">{{E(BrandName)}}</div><div style="font-size:12px;color:#7c3aed;">Personalised OET preparation</div></td>
                            </tr></table>
                          </td></tr>
                          <tr><td style="padding:14px 28px 4px;">
                            <div style="font-size:11px;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:#0a7a52;">{{(allNew ? "&#10003; Access granted" : "&#10003; Access updated")}}</div>
                            <h1 style="font-size:26px;margin:8px 0 14px;color:#0f1b3d;">{{E(BuildHeadline(items))}}</h1>
                            <p style="font-size:15px;line-height:1.6;margin:0 0 10px;">{{E(Greeting(firstName))}}</p>
                            <p style="font-size:15px;line-height:1.6;margin:0 0 16px;">{{intro}}</p>
                            {{rows}}
                            <p style="font-size:15px;line-height:1.6;margin:8px 0 18px;">{{E(UsageSentence(items))}}</p>
                            <p style="text-align:center;margin:0 0 6px;"><a href="{{E(dashboardUrl)}}" style="display:inline-block;padding:14px 28px;background:#7c3aed;color:#ffffff;text-decoration:none;border-radius:10px;font-weight:700;font-size:15px;">Open My Dashboard &rarr;</a></p>
                            <p style="text-align:center;font-size:12px;color:#64708a;margin:0 0 18px;">{{E(dashboardUrl)}}</p>
                            <p style="font-size:14px;line-height:1.6;margin:0 0 16px;color:#44506b;">If you have more than one active course or package, you can find them together under <strong>My Active Courses &amp; Packages</strong>.</p>
                            <p style="font-size:15px;line-height:1.6;margin:0 0 24px;">Best wishes,<br /><strong>{{E(BrandName)}} Team</strong></p>
                          </td></tr>
                        </table>
                      </td></tr>
                    </table>
                  </body>
                </html>
                """;

        static string Row(string label, string valueHtml)
            => $"<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\"><tr><td style=\"font-size:14px;color:#64708a;padding:3px 0;\">{label}</td><td align=\"right\" style=\"font-size:14px;color:#0f1b3d;padding:3px 0;\">{valueHtml}</td></tr></table>";
    }
}

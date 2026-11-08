using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.EmailCampaigns;

/// <summary>
/// The small, safe markup an owner writes a campaign message in. Raw HTML is never accepted: every character is encoded first and only
/// these patterns become formatting, so a message can never carry a script, a tracking pixel or a hidden link.
/// <list type="bullet">
/// <item>A blank line starts a new paragraph; a single line break stays a line break.</item>
/// <item><c>## Heading</c> on its own line is a heading; lines starting with <c>- </c> are a bullet list.</item>
/// <item><c>**bold**</c>, <c>*italic*</c> and <c>[label](https://address)</c> (http, https or mailto only).</item>
/// </list>
/// </summary>
public static partial class EmailCampaignMarkup
{
    public const string Ink = "#0f1b3d";
    public const string Accent = "#6d28d9";

    [GeneratedRegex(@"\[([^\[\]]{1,200})\]\((https?://[^\s()*""<>]{1,2000}|mailto:[^\s()*""<>]{1,200})\)", RegexOptions.CultureInvariant)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"\*\*(?=\S)(.+?)(?<=\S)\*\*", RegexOptions.CultureInvariant)]
    private static partial Regex BoldPattern();

    [GeneratedRegex(@"(?<![*\w])\*(?=[^\s*])([^*\n]+?)(?<=[^\s*])\*(?![*\w])", RegexOptions.CultureInvariant)]
    private static partial Regex ItalicPattern();

    private static string[] Lines(string? markup)
        => (markup ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>The message as inline-styled HTML paragraphs, headings and lists (empty for empty text).</summary>
    public static string ToHtml(string? markup)
    {
        var html = new StringBuilder();
        var paragraph = new List<string>();
        var items = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            html.Append("<p style=\"font-size:16px;line-height:1.65;margin:0 0 16px;color:").Append(Ink).Append(";\">")
                .Append(string.Join("<br />", paragraph.Select(Inline))).Append("</p>");
            paragraph.Clear();
        }

        void FlushList()
        {
            if (items.Count == 0) return;
            html.Append("<ul style=\"font-size:16px;line-height:1.65;margin:0 0 16px;padding-left:22px;color:").Append(Ink).Append(";\">");
            foreach (var item in items) html.Append("<li style=\"margin:0 0 6px;\">").Append(Inline(item)).Append("</li>");
            html.Append("</ul>");
            items.Clear();
        }

        foreach (var raw in Lines(markup))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                FlushParagraph();
                FlushList();
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushParagraph();
                FlushList();
                html.Append("<h2 style=\"font-size:21px;line-height:1.3;margin:22px 0 10px;color:").Append(Ink).Append(";\">")
                    .Append(Inline(line[3..].Trim())).Append("</h2>");
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                FlushParagraph();
                items.Add(line[2..].Trim());
            }
            else
            {
                FlushList();
                paragraph.Add(line);
            }
        }

        FlushParagraph();
        FlushList();
        return html.ToString();
    }

    /// <summary>The same message as plain text for the text part of the email.</summary>
    public static string ToText(string? markup)
    {
        var text = new StringBuilder();
        foreach (var raw in Lines(markup))
        {
            var line = raw.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal)) line = line[3..].Trim().ToUpperInvariant();
            line = LinkPattern().Replace(line, match => $"{match.Groups[1].Value} ({match.Groups[2].Value})");
            line = BoldPattern().Replace(line, "$1");
            line = ItalicPattern().Replace(line, "$1");
            text.Append(line).Append('\n');
        }

        return Regex.Replace(text.ToString().Trim(), "\n{3,}", "\n\n");
    }

    private static string Inline(string value)
    {
        var encoded = WebUtility.HtmlEncode(value);
        encoded = LinkPattern().Replace(encoded, match =>
            $"<a href=\"{match.Groups[2].Value}\" style=\"color:{Accent};font-weight:700;text-decoration:underline;\">{match.Groups[1].Value}</a>");
        encoded = BoldPattern().Replace(encoded, "<strong>$1</strong>");
        return ItalicPattern().Replace(encoded, "<em>$1</em>");
    }
}

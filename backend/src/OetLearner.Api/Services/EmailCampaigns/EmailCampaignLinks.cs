using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.EmailCampaigns;

/// <summary>One page the owner may point a campaign button at.</summary>
public sealed record EmailCampaignDestinationOption(string Id, string Title, string Path, string Group);

public sealed record EmailCampaignLinkCheck(bool Ok, bool Blocking, string? Message);

/// <summary>
/// Everything about the addresses in a campaign: the approved destinations, the safety checks on a custom address, the opaque tokens in
/// each person's links, and the public URLs the email carries. No address in a campaign email contains an email address or a name.
/// </summary>
public sealed partial class EmailCampaignLinks(PlatformLinkService links)
{
    /// <summary>The verified route of the Subscription &amp; Packages page (companion destination id "subscriptions").</summary>
    public const string PackagesPath = "/subscriptions";

    /// <summary>Cookie that carries the clicked campaign (an opaque token, never an address) to checkout.</summary>
    public const string CookieName = "oet_ec";

    /// <summary>A test email's links use this prefix plus the campaign id instead of a recipient token.</summary>
    public const string TestPrefix = "test-";

    [GeneratedRegex("^[A-Za-z0-9_-]{22}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClickTokenPattern();

    [GeneratedRegex("^test-[a-f0-9]{32}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex TestTokenPattern();

    [GeneratedRegex("^[a-f0-9]{32}\\.(jpg|png|webp)\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ImageFilePattern();

    public static bool IsClickToken(string? value) => value is not null && ClickTokenPattern().IsMatch(value);

    public static bool IsTestToken(string? value) => value is not null && TestTokenPattern().IsMatch(value);

    public static bool IsImageFile(string? value) => value is not null && ImageFilePattern().IsMatch(value);

    public static string NewClickToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));

    public static string NewRecipientId() => "ecr-" + Guid.NewGuid().ToString("N");

    public static string NewRoundId() => "ecrd-" + Guid.NewGuid().ToString("N");

    public static string NewCampaignId() => Guid.NewGuid().ToString("N");

    /// <summary>One line per person per round, derived from the round and the normalised address: the same pair can never get a second line.</summary>
    public static string IdempotencyKey(string roundId, string normalizedEmail)
        => $"ec:{roundId}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail)))[..32].ToLowerInvariant()}";

    public static string TestToken(string campaignId) => TestPrefix + campaignId;

    public string ClickUrl(string token) => links.BuildApiUrl($"/v1/public/email-campaigns/c/{token}");

    public string UnsubscribeUrl(string token) => links.BuildApiUrl($"/v1/public/email-campaigns/u/{token}");

    public string ImageUrl(string file) => links.BuildApiUrl($"/v1/public/email-campaigns/images/{file}");

    /// <summary>True when the public Web App and API addresses are both set, so every link in an email can be absolute.</summary>
    public bool PublicAddressesConfigured
        => links.BuildApiUrl("/").StartsWith("http", StringComparison.OrdinalIgnoreCase)
           && links.BuildWebUrl("/").StartsWith("http", StringComparison.OrdinalIgnoreCase);

    public string WebHome => links.BuildWebUrl("/");

    // ── Destinations ──────────────────────────────────────────────────────────

    /// <summary>Pages from the companion's verified route registry that need no parameter: safe to point a button at.</summary>
    public IReadOnlyList<EmailCampaignDestinationOption> ApprovedPages()
        => CompanionDestinationRegistry.CatalogForIndexing
            .Where(destination => destination is { SupersededById: null, Unmapped: false }
                                  && !string.IsNullOrWhiteSpace(destination.Path)
                                  && destination.Path.StartsWith('/')
                                  && !destination.Path.Contains('{'))
            .Select(destination => new EmailCampaignDestinationOption(destination.Id, destination.Title, destination.Path, destination.Kind.ToString()))
            .OrderBy(option => option.Group, StringComparer.Ordinal)
            .ThenBy(option => option.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The absolute address the button opens, or a plain-words reason it cannot be used. "none" has no address and no error.</summary>
    public (string? Url, string? Error) ResolveDestination(string? kind, string? value)
    {
        switch (kind)
        {
            case EmailCampaignDestinationKinds.None:
            case null:
            case "":
                return (null, null);
            case EmailCampaignDestinationKinds.Packages:
                return (links.BuildWebUrl(PackagesPath), null);
            case EmailCampaignDestinationKinds.AppPage:
            {
                var id = value?.Trim();
                var page = ApprovedPages().FirstOrDefault(option => string.Equals(option.Id, id, StringComparison.Ordinal));
                return page is null
                    ? (null, "That page is not on the approved list. Pick one from the list.")
                    : (links.BuildWebUrl(page.Path), null);
            }
            case EmailCampaignDestinationKinds.CustomUrl:
                return ValidateCustomUrl(value);
            default:
                return (null, "Choose where the button goes.");
        }
    }

    /// <summary>True when the address is on one of our own hosts (the Web App, the API or the marketing website).</summary>
    public bool IsOwnHost(string host)
    {
        host = host.ToLowerInvariant();
        foreach (var own in new[] { links.BuildWebUrl("/"), links.BuildApiUrl("/") })
        {
            if (Uri.TryCreate(own, UriKind.Absolute, out var uri) && string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase)) return true;
        }

        var parent = Tunables.EmailCampaignCookieDomain.Value.Trim().TrimStart('.').ToLowerInvariant();
        return parent.Length > 0 && (host == parent || host.EndsWith("." + parent, StringComparison.Ordinal));
    }

    /// <summary>Format and safety checks for a typed address: a full public https address, no credentials, no private network names.</summary>
    public (string? Url, string? Error) ValidateCustomUrl(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return (null, "Enter the address the button should open.");
        if (text.Length > 1000) return (null, "That address is too long.");
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return (null, "Use a full address that starts with https://");
        if (!string.IsNullOrEmpty(uri.UserInfo)) return (null, "Addresses with a username or password are not allowed.");
        if (!uri.IsDefaultPort) return (null, "Use the standard https address without a port number.");

        var host = uri.IdnHost.ToLowerInvariant();
        if (!LooksLikePublicHost(host)) return (null, "That does not look like a public website address.");

        var allowed = Tunables.EmailCampaignAllowedHosts.Value;
        if (allowed.Count > 0 && !IsOwnHost(host)
            && !allowed.Any(entry =>
            {
                var approved = entry.Trim().TrimStart('.').ToLowerInvariant();
                return approved.Length > 0 && (host == approved || host.EndsWith("." + approved, StringComparison.Ordinal));
            }))
        {
            return (null, "That website is not on the approved external host list (Admin > Settings > All backend tunables > Email campaigns).");
        }

        return (uri.AbsoluteUri, null);
    }

    private static bool LooksLikePublicHost(string host)
    {
        if (host.Length is 0 or > 253 || !host.Contains('.')) return false;
        if (IPAddress.TryParse(host, out _)) return false;
        if (host is "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)) return false;
        foreach (var suffix in new[] { ".local", ".internal", ".lan", ".home", ".corp", ".intranet", ".test", ".invalid", ".example" })
        {
            if (host.EndsWith(suffix, StringComparison.Ordinal)) return false;
        }

        return host.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-');
    }

    /// <summary>Adds the standard campaign attribution to an address on our own site so Marketing Analytics reports it; other sites are left exactly as typed.</summary>
    public string WithAttribution(string url, string campaignName)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsOwnHost(uri.IdnHost)) return url;
        var slug = Slug(campaignName);
        var result = QueryHelpers.AddQueryString(url, "utm_source", "email");
        result = QueryHelpers.AddQueryString(result, "utm_medium", "campaign");
        return QueryHelpers.AddQueryString(result, "utm_campaign", slug);
    }

    public static string Slug(string? name)
    {
        var slug = new StringBuilder();
        foreach (var ch in (name ?? string.Empty).Trim().ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(ch);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
            if (slug.Length >= 40) break;
        }

        var text = slug.ToString().Trim('-');
        return text.Length == 0 ? "campaign" : text;
    }

    // ── Live link check (custom addresses only) ───────────────────────────────

    // A private client: it connects only to public addresses, checked at connect time, so a hostile redirect or a DNS answer that
    // points at the internal network can never be followed.
    private static readonly HttpClient ProbeClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 3,
        ConnectTimeout = TimeSpan.FromSeconds(6),
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            var publicAddresses = addresses.Where(address => !IsPrivate(address)).ToArray();
            if (publicAddresses.Length == 0) throw new HttpRequestException("The address points at a private network.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(publicAddresses, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
    };

    internal static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.Equals(IPAddress.IPv6Any)
                   || (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
        }

        var b = address.GetAddressBytes();
        return b[0] == 0 || b[0] == 10 || b[0] == 127
               || (b[0] == 100 && b[1] is >= 64 and <= 127)
               || (b[0] == 169 && b[1] == 254)
               || (b[0] == 172 && b[1] is >= 16 and <= 31)
               || (b[0] == 192 && b[1] == 168)
               || b[0] >= 224;
    }

    /// <summary>Opens the address once and says whether it answers. Only custom addresses are probed; our own pages are checked by their route.</summary>
    public async Task<EmailCampaignLinkCheck> ProbeAsync(string url, CancellationToken ct)
    {
        try
        {
            using var head = new HttpRequestMessage(HttpMethod.Head, url);
            head.Headers.UserAgent.ParseAdd("OETCampaignLinkCheck/1.0");
            using var response = await ProbeClient.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct);
            var status = (int)response.StatusCode;
            if (status is 405 or 501)
            {
                using var get = new HttpRequestMessage(HttpMethod.Get, url);
                get.Headers.UserAgent.ParseAdd("OETCampaignLinkCheck/1.0");
                using var second = await ProbeClient.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, ct);
                status = (int)second.StatusCode;
            }

            if (status < 400) return new EmailCampaignLinkCheck(true, false, null);
            if (status is 401 or 403 or 429)
                return new EmailCampaignLinkCheck(false, false, $"The website answered {status} to an automatic check. It may still open for people; test the button from the received email.");
            return new EmailCampaignLinkCheck(false, true, $"The button address answered {status}. Fix the address before sending.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new EmailCampaignLinkCheck(false, true, "The button address could not be reached. Check it and try again.");
        }
    }
}

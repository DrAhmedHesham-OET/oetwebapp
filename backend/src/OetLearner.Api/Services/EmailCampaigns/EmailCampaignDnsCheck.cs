using System.Net.Http.Headers;
using System.Text.Json;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.EmailCampaigns;

/// <summary>
/// An on-demand, admin-only look at the public DNS of the campaign sender's domain: SPF, DKIM and DMARC. It only reads public records
/// (through Google's public DNS-over-HTTPS service), writes nothing, never runs on a schedule and changes no DNS. It exists because
/// the owner's brief asks to verify the sending domain's authentication before any real send.
/// </summary>
public sealed class EmailCampaignDnsCheck(IRuntimeSettingsProvider runtimeSettings, TimeProvider clock)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public async Task<EmailCampaignDnsReport> RunAsync(CancellationToken ct)
    {
        var email = (await runtimeSettings.GetAsync(ct)).Email;
        var (address, _) = EmailLanes.ResolveSender(email.ToSnapshot(), EmailLane.Marketing);
        var domain = (address ?? string.Empty).Split('@').Last().Trim().ToLowerInvariant();
        var records = new List<EmailCampaignDnsRecord>();
        if (domain.Length == 0 || !domain.Contains('.'))
        {
            records.Add(new EmailCampaignDnsRecord("Sender domain", "Marketing sender address", false, null, "No marketing sender address is configured, so there is no domain to check."));
            return new EmailCampaignDnsReport(domain, clock.GetUtcNow(), records);
        }

        string? dkim = null;
        foreach (var selector in new[] { "brevo1", "brevo2" })
        {
            var found = (await QueryAsync($"{selector}._domainkey.{domain}", "CNAME", ct)).FirstOrDefault();
            if (found is not null)
            {
                dkim = $"{selector}._domainkey -> {found}";
                break;
            }
        }

        if (dkim is null)
        {
            var legacy = (await QueryAsync($"mail._domainkey.{domain}", "TXT", ct)).Any(value => value.Contains("p=", StringComparison.OrdinalIgnoreCase));
            if (legacy) dkim = "mail._domainkey TXT key present";
        }

        var spf = (await QueryAsync(domain, "TXT", ct)).FirstOrDefault(value => value.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase));
        // Mail sent through Brevo passes SPF on Brevo's own bounce domain and passes DMARC through the aligned DKIM key, so a domain SPF
        // record that does not list Brevo is only advice when DKIM is missing too.
        var spfNamesBrevo = spf is not null
            && (spf.Contains("brevo", StringComparison.OrdinalIgnoreCase) || spf.Contains("sendinblue", StringComparison.OrdinalIgnoreCase));
        records.Add(new EmailCampaignDnsRecord(
            "SPF", $"TXT on {domain}", spf is not null, spf,
            spf is null
                ? "No SPF record. Receiving mail servers may reject or spam-folder your email. Add one that includes your mail provider."
                : spfNamesBrevo
                    ? null
                    : dkim is not null
                        ? "Optional: this record does not list Brevo (include:spf.brevo.com). Not needed while the DKIM key below is present, because DMARC passes through DKIM; add it only if you want a tidier setup."
                        : "This record does not list Brevo (include:spf.brevo.com) and no Brevo DKIM key was found, so DMARC may fail. Authenticate the domain in Brevo or add the include."));

        records.Add(new EmailCampaignDnsRecord(
            "DKIM", $"brevo1/brevo2 CNAME or mail TXT on _domainkey.{domain}", dkim is not null, dkim,
            dkim is null ? "No Brevo DKIM key found. Authenticate the domain in the Brevo dashboard (Senders & IP > Domains) so Gmail trusts the mail." : null));

        var dmarc = (await QueryAsync($"_dmarc.{domain}", "TXT", ct)).FirstOrDefault(value => value.StartsWith("v=DMARC1", StringComparison.OrdinalIgnoreCase));
        records.Add(new EmailCampaignDnsRecord(
            "DMARC", $"TXT on _dmarc.{domain}", dmarc is not null, dmarc,
            dmarc is null
                ? "No DMARC record. Gmail and Yahoo expect one from senders of bulk email."
                : dmarc.Contains("p=none", StringComparison.OrdinalIgnoreCase)
                    ? "Policy is 'none' (monitoring only). That is a safe start; 'quarantine' later gives stronger protection."
                    : null));

        return new EmailCampaignDnsReport(domain, clock.GetUtcNow(), records);
    }

    private static async Task<IReadOnlyList<string>> QueryAsync(string name, string type, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://dns.google/resolve?name={Uri.EscapeDataString(name)}&type={type}");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-json"));
            using var response = await Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return [];
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!document.RootElement.TryGetProperty("Answer", out var answers) || answers.ValueKind != JsonValueKind.Array) return [];

            var values = new List<string>();
            foreach (var answer in answers.EnumerateArray())
            {
                if (answer.TryGetProperty("data", out var data) && data.GetString() is { } text)
                {
                    // A TXT answer arrives quoted and split into 255-character pieces: join them back.
                    values.Add(text.Replace("\" \"", string.Empty).Trim('"').TrimEnd('.'));
                }
            }

            return values;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return [];
        }
    }
}

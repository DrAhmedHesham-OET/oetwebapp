using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Security;

/// <summary>
/// ProxyCheck.io v3 lookup (owner brief 10 Dec 2026). Only a public, parsed IP address is sent, from the server, with the key in the
/// query string the provider requires (the named HTTP client has its logging removed so the key never reaches a log line). A
/// confirmed VPN, proxy or Tor detection at or above the admin confidence floor is "anonymizer"; hosting, scraper, risk and
/// "anonymous" alone are review signals and never a block. Every failure (no key, time-out, denied, quota used up, invalid body)
/// is reported through <see cref="CheckAsync"/> as an unverified outcome so the one-time trial can fail closed; <see cref="LookupAsync"/>
/// keeps the fail-open contract sign-in risk relies on.
/// </summary>
public sealed class ProxycheckIpIntelligenceService(
    IHttpClientFactory httpClientFactory,
    IRuntimeSettingsProvider settingsProvider,
    IMemoryCache cache,
    ILogger<ProxycheckIpIntelligenceService> logger) : IIpIntelligenceService
{
    public const string HttpClientName = "ProxycheckIpIntelligence";
    private static readonly SemaphoreSlim Gate = new(8, 8);
    private static TimeSpan CacheDuration => TimeSpan.FromMinutes(Tunables.SecurityIpIntelligenceCacheMinutes.Value);

    public async Task<IpIntelligence?> LookupAsync(string? ipAddress, CancellationToken ct)
        => (await CheckAsync(ipAddress, ct)).Intel;

    public async Task<IpLookupOutcome> CheckAsync(string? ipAddress, CancellationToken ct)
    {
        if (!IpinfoIpIntelligenceService.TryNormalizePublicIp(ipAddress, out var ip))
        {
            // A private or loopback address (local development, an internal hop) has nothing to look up: not a failure.
            return IpLookupOutcome.Ok(new IpIntelligence(false, false, IpIntelligenceProviders.Proxycheck));
        }

        var settings = (await settingsProvider.GetAsync(ct)).IpIntelligence;
        if (!string.Equals(settings.Provider, IpIntelligenceProviders.Proxycheck, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(settings.ProxycheckApiKey))
        {
            return IpLookupOutcome.Fail("not_configured");
        }

        var cacheKey = $"security:proxycheck:{ip}";
        if (cache.TryGetValue<IpIntelligence>(cacheKey, out var cached) && cached is not null)
        {
            return IpLookupOutcome.Ok(cached);
        }

        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(2), ct))
        {
            logger.LogWarning("ProxyCheck lookup skipped: too many lookups in flight.");
            return IpLookupOutcome.Fail("busy");
        }

        try
        {
            var url = $"v3/{Uri.EscapeDataString(ip)}?key={Uri.EscapeDataString(settings.ProxycheckApiKey!)}";
            using var response = await httpClientFactory.CreateClient(HttpClientName)
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;

            if (!response.IsSuccessStatusCode || status is null || (status != "ok" && status != "warning"))
            {
                var code = (int)response.StatusCode == 429 ? "quota_or_rate_limit"
                    : (int)response.StatusCode is 401 or 403 ? "key_rejected"
                    : "provider_error";
                logger.LogWarning("ProxyCheck lookup not usable: provider status {Status}, http {Http}.", status ?? "(none)", (int)response.StatusCode);
                return IpLookupOutcome.Fail(code);
            }

            if (status == "warning")
            {
                // Within 10% of the daily allowance, a burst token used or a per-second warning: the answer is valid, the operator should know.
                logger.LogWarning("ProxyCheck returned a warning status (quota or rate-limit pressure); the answer is still used.");
            }

            // The answer is keyed by the address as ProxyCheck writes it (an IPv6 address may be spelled differently), so fall back to the one object that has detections.
            JsonElement node = default;
            var haveNode = root.TryGetProperty(ip, out node) && node.ValueKind == JsonValueKind.Object;
            if (!haveNode)
            {
                foreach (var prop in root.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Object && prop.Value.TryGetProperty("detections", out _))
                    {
                        node = prop.Value;
                        haveNode = true;
                        break;
                    }
                }
            }
            if (!haveNode || !node.TryGetProperty("detections", out var det) || det.ValueKind != JsonValueKind.Object)
            {
                return IpLookupOutcome.Fail("invalid_response");
            }

            bool Flag(string name) => det.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
            int? Int(string name) => det.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

            var tor = Flag("tor");
            var vpn = Flag("vpn");
            var proxy = Flag("proxy");
            var confidence = Int("confidence");
            var floor = Tunables.FreeTrialVpnMinConfidence.Value;
            // A missing confidence is treated as confident (the provider only omits it for static lists); Tor is a public exit list and always counts.
            var confident = tor || confidence is null || confidence >= floor;

            var intel = new IpIntelligence(
                IsAnonymizer: (tor || vpn || proxy) && confident,
                IsDatacenter: Flag("hosting"),
                Provider: IpIntelligenceProviders.Proxycheck,
                IsTor: tor,
                IsVpn: vpn,
                IsProxy: proxy,
                Risk: Int("risk"),
                Confidence: confidence);

            cache.Set(cacheKey, intel, CacheDuration);
            return IpLookupOutcome.Ok(intel);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("ProxyCheck lookup timed out.");
            return IpLookupOutcome.Fail("timeout");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "ProxyCheck request failed.");
            return IpLookupOutcome.Fail("provider_error");
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "ProxyCheck returned invalid JSON.");
            return IpLookupOutcome.Fail("invalid_response");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "ProxyCheck lookup failed unexpectedly.");
            return IpLookupOutcome.Fail("provider_error");
        }
        finally
        {
            Gate.Release();
        }
    }
}

/// <summary>Chooses the configured provider (off / ipinfo / proxycheck) per call so an admin change applies without a restart.</summary>
public sealed class RoutingIpIntelligenceService(
    IRuntimeSettingsProvider settingsProvider,
    IpinfoIpIntelligenceService ipinfo,
    ProxycheckIpIntelligenceService proxycheck) : IIpIntelligenceService
{
    public async Task<IpIntelligence?> LookupAsync(string? ipAddress, CancellationToken ct)
        => (await CheckAsync(ipAddress, ct)).Intel;

    public async Task<IpLookupOutcome> CheckAsync(string? ipAddress, CancellationToken ct)
    {
        var provider = (await settingsProvider.GetAsync(ct)).IpIntelligence.Provider;
        if (string.Equals(provider, IpIntelligenceProviders.Proxycheck, StringComparison.Ordinal))
            return await proxycheck.CheckAsync(ipAddress, ct);
        if (string.Equals(provider, IpIntelligenceProviders.Ipinfo, StringComparison.Ordinal))
        {
            var intel = await ipinfo.LookupAsync(ipAddress, ct);
            return intel is null ? IpLookupOutcome.Fail("unavailable") : IpLookupOutcome.Ok(intel);
        }
        return IpLookupOutcome.Fail("not_configured");
    }
}

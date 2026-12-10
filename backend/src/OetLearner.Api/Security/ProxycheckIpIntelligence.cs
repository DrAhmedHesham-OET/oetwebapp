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
    private const string OutageCacheKey = "security:proxycheck:outage";
    private static readonly SemaphoreSlim Gate = new(8, 8);
    private static TimeSpan CacheDuration => TimeSpan.FromMinutes(Tunables.SecurityIpIntelligenceCacheMinutes.Value);

    public async Task<IpIntelligence?> LookupAsync(string? ipAddress, CancellationToken ct)
        => (await CheckAsync(ipAddress, ct)).Intel;

    public Task<IpLookupOutcome> CheckAsync(string? ipAddress, CancellationToken ct)
        => CoreAsync(ipAddress, null, null, ct);

    /// <summary>
    /// Admin-only failure drill (owner brief 10 Dec 2026: "test invalid keys and timeouts"): runs the real lookup and parser with a deliberately
    /// wrong key or a 1 ms deadline, never reading or writing the lookup cache or the quota/key outage memory, so the live settings, the saved
    /// key and every learner are unaffected. Not reachable from any learner route.
    /// </summary>
    public Task<IpLookupOutcome> DrillAsync(string? ipAddress, string drill, CancellationToken ct)
        => drill switch
        {
            "invalid_key" => CoreAsync(ipAddress, "invalid-key-drill-0000000000", null, ct),
            "timeout" => CoreAsync(ipAddress, null, TimeSpan.FromMilliseconds(1), ct),
            _ => throw new ArgumentException("drill must be 'invalid_key' or 'timeout'.", nameof(drill)),
        };

    private async Task<IpLookupOutcome> CoreAsync(string? ipAddress, string? keyOverride, TimeSpan? timeoutOverride, CancellationToken ct)
    {
        var drill = keyOverride is not null || timeoutOverride is not null;
        if (!IpinfoIpIntelligenceService.TryNormalizePublicIp(ipAddress, out var ip))
        {
            // A private or loopback address (local development, an internal hop) has nothing to look up: not a failure.
            return IpLookupOutcome.Ok(new IpIntelligence(false, false, IpIntelligenceProviders.Proxycheck));
        }

        var settings = (await settingsProvider.GetAsync(ct)).IpIntelligence;
        var apiKey = keyOverride ?? settings.ProxycheckApiKey;
        if (!string.Equals(settings.Provider, IpIntelligenceProviders.Proxycheck, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(apiKey))
        {
            return IpLookupOutcome.Fail("not_configured");
        }

        var cacheKey = $"security:proxycheck:{ip}";
        if (!drill && cache.TryGetValue<IpIntelligence>(cacheKey, out var cached) && cached is not null)
        {
            return IpLookupOutcome.Ok(cached);
        }

        // Free-allowance protection (owner brief 10 Dec 2026): once the provider says the quota or the key is the problem, every address would
        // fail the same way, so the failure is remembered for a minute instead of spending a call (and a request's time) on each learner.
        // The one-time trial treats it as an unverified check and defers the free start without touching credits; paid access never reads this.
        if (!drill && cache.TryGetValue<string>(OutageCacheKey, out var outage) && outage is not null)
        {
            return IpLookupOutcome.Fail(outage);
        }

        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(2), ct))
        {
            logger.LogWarning("ProxyCheck lookup skipped: too many lookups in flight.");
            return IpLookupOutcome.Fail("busy");
        }

        try
        {
            var url = $"v3/{Uri.EscapeDataString(ip)}?key={Uri.EscapeDataString(apiKey!)}";
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (timeoutOverride is { } limit) deadline.CancelAfter(limit);
            using var response = await httpClientFactory.CreateClient(HttpClientName)
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token);

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;

            if (!response.IsSuccessStatusCode || status is null || (status != "ok" && status != "warning"))
            {
                var code = (int)response.StatusCode == 429 ? "quota_or_rate_limit"
                    : (int)response.StatusCode is 401 or 403 ? "key_rejected"
                    : "provider_error";
                logger.LogWarning("ProxyCheck lookup not usable: provider status {Status}, http {Http}.", status ?? "(none)", (int)response.StatusCode);
                if (!drill && code is "quota_or_rate_limit" or "key_rejected") cache.Set(OutageCacheKey, code, TimeSpan.FromSeconds(60));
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

            if (!drill) cache.Set(cacheKey, intel, CacheDuration);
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

using System.Text.Json;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Security;

/// <summary>
/// The result of one Cloudflare Turnstile verification. <see cref="Code"/> is never a token or a secret. <see cref="ProviderCodes"/> is the
/// provider's own error code list (for example <c>timeout-or-duplicate</c>, <c>invalid-input-secret</c>, <c>http_500</c>), reduced to plain
/// lowercase identifiers so it is safe to log and to store for diagnostics (incident repair 11 Dec 2026): it is never shown to a learner.
/// </summary>
public sealed record TurnstileResult(bool Passed, bool Enforced, string? Code, string? ProviderCodes = null)
{
    public static TurnstileResult NotEnforced { get; } = new(true, false, null);
    public static TurnstileResult Pass { get; } = new(true, true, null);
    public static TurnstileResult Fail(string code, string? providerCodes = null) => new(false, true, code, providerCodes);
}

public interface ITurnstileVerifier
{
    /// <summary>Whether Turnstile is both configured and switched on for this surface. When false nothing is checked.</summary>
    Task<bool> IsEnforcedAsync(string surface, CancellationToken ct);

    /// <summary>Verifies one token on the server (the widget alone is not security). Never throws, never logs the token.</summary>
    Task<TurnstileResult> VerifyAsync(string surface, string? token, string expectedAction, string? remoteIp, CancellationToken ct);

    /// <summary>Admin diagnostic: asks Cloudflare to verify one deliberately invalid token with the saved secret and reports what it answered. Never throws.</summary>
    Task<TurnstileProbeResult> ProbeAsync(CancellationToken ct);
}

/// <summary>What one diagnostic siteverify call showed. No key, token or secret is ever in it.</summary>
/// <param name="Verdict">not_configured, secret_accepted (Cloudflare knew the secret and refused only our invalid token), secret_rejected, provider_error, unreachable, unexpected_success.</param>
public sealed record TurnstileProbeResult(bool Configured, bool SiteKeyIsBuiltIn, string Verdict, string? ProviderCodes, int? Http, long Milliseconds);

public static class TurnstileSurfaces
{
    public const string SignUp = "signup";
    public const string SignIn = "signin";
    public const string TrialClaim = "trial_claim";
    public const string AdsGuest = "ads_guest";

    public static bool SurfaceOn(string surface) => surface switch
    {
        SignUp => Tunables.TurnstileOnSignUp.Value,
        SignIn => Tunables.TurnstileOnSignIn.Value,
        TrialClaim => Tunables.TurnstileOnTrialClaim.Value,
        AdsGuest => Tunables.TurnstileOnAdsGuest.Value,
        _ => false,
    };
}

/// <summary>
/// Cloudflare Turnstile server-side verification (owner brief 10 Dec 2026). POSTs the token to siteverify with the secret key, then
/// checks success, the website hostname against the admin allow-list, and the action the page asked for. A token is single-use:
/// Cloudflare itself refuses a second siteverify for the same token ("timeout-or-duplicate"), which is reported as expired_or_replayed.
/// The secret and the token are never logged; the secret lives only in the encrypted runtime settings.
/// </summary>
public sealed class TurnstileVerifier(
    IHttpClientFactory httpClientFactory,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<TurnstileVerifier> logger) : ITurnstileVerifier
{
    public const string HttpClientName = "CloudflareTurnstile";
    private const int MaxTokenLength = 2048;

    public async Task<bool> IsEnforcedAsync(string surface, CancellationToken ct)
    {
        if (!Tunables.TurnstileEnforced.Value || !TurnstileSurfaces.SurfaceOn(surface)) return false;
        try { return (await settingsProvider.GetAsync(ct)).Turnstile.IsConfigured; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Settings unreadable: the keys cannot be used, so nothing can be enforced (the readiness check reports it separately).
            logger.LogWarning(ex, "Turnstile settings could not be read; the check is skipped for this request.");
            return false;
        }
    }

    public async Task<TurnstileResult> VerifyAsync(string surface, string? token, string expectedAction, string? remoteIp, CancellationToken ct)
    {
        if (!await IsEnforcedAsync(surface, ct)) return TurnstileResult.NotEnforced;
        if (string.IsNullOrWhiteSpace(token)) return TurnstileResult.Fail("missing_token");
        token = token.Trim();
        if (token.Length > MaxTokenLength) return TurnstileResult.Fail("invalid_token");

        // Trimmed: a secret pasted with a trailing space or line break is rejected by Cloudflare as invalid-input-secret, which looked like an outage.
        var secret = (await settingsProvider.GetAsync(ct)).Turnstile.SecretKey?.Trim();
        if (string.IsNullOrWhiteSpace(secret)) return TurnstileResult.NotEnforced;

        // One idempotency key per verification, reused by every retry below: Cloudflare then treats a retry of the same token as the same
        // call (not a replay), so a transient provider hiccup never burns the learner's single-use token.
        var idempotencyKey = Guid.NewGuid().ToString("N");
        var attempts = Math.Clamp(Tunables.TurnstileVerifyAttempts.Value, 1, 4);
        TurnstileResult result = TurnstileResult.Fail("provider_unavailable");
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            result = await AttemptAsync(secret, token, expectedAction, idempotencyKey, remoteIp, ct);
            if (result.Code != "provider_unavailable") break;
            if (attempt < attempts) await Task.Delay(250 * attempt, ct);
        }
        return result;
    }

    private async Task<TurnstileResult> AttemptAsync(string secret, string token, string expectedAction, string idempotencyKey, string? remoteIp, CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("secret", secret),
            new("response", token),
            new("idempotency_key", idempotencyKey),
        };
        if (!string.IsNullOrWhiteSpace(remoteIp)) form.Add(new("remoteip", remoteIp));

        try
        {
            using var response = await httpClientFactory.CreateClient(HttpClientName)
                .PostAsync("turnstile/v0/siteverify", new FormUrlEncodedContent(form), ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Turnstile siteverify answered http {Http}.", (int)response.StatusCode);
                return TurnstileResult.Fail("provider_unavailable", $"http_{(int)response.StatusCode}");
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            var success = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
            if (!success)
            {
                var codes = root.TryGetProperty("error-codes", out var ec) && ec.ValueKind == JsonValueKind.Array
                    ? ec.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToArray()
                    : [];
                var safeCodes = SafeProviderCodes(codes);
                if (codes.Contains("timeout-or-duplicate")) return TurnstileResult.Fail("expired_or_replayed", safeCodes);
                if (codes.Any(c => c is "invalid-input-secret" or "missing-input-secret"))
                {
                    logger.LogError("Turnstile rejected the configured secret key (provider codes {ProviderCodes}); sign-up and claim checks cannot pass until it is corrected.", safeCodes);
                    return TurnstileResult.Fail("provider_unavailable", safeCodes);
                }
                if (codes.Any(c => c is "internal-error")) return TurnstileResult.Fail("provider_unavailable", safeCodes);
                // invalid-input-response, bad-request ...: the token itself was refused. Logged without the token.
                logger.LogInformation("Turnstile refused a token (provider codes {ProviderCodes}).", safeCodes);
                return TurnstileResult.Fail("invalid_token", safeCodes);
            }

            var hostname = root.TryGetProperty("hostname", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
            if (!HostnameAllowed(hostname))
            {
                // The hostname is a public site name (never personal data); logging it shows which origin the widget really ran on (apps, WebViews).
                logger.LogWarning("Turnstile token was issued for hostname {Hostname}, which is not on the allowed list.", SafeHostname(hostname));
                return TurnstileResult.Fail("hostname_mismatch", "hostname_not_allowed");
            }

            var action = root.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            if (!string.Equals(action, expectedAction, StringComparison.Ordinal)) return TurnstileResult.Fail("action_mismatch", "action_not_expected");

            return TurnstileResult.Pass;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Turnstile siteverify timed out.");
            return TurnstileResult.Fail("provider_unavailable", "timeout");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            logger.LogWarning(ex, "Turnstile siteverify could not be completed.");
            return TurnstileResult.Fail("provider_unavailable", "network_error");
        }
    }

    public async Task<TurnstileProbeResult> ProbeAsync(CancellationToken ct)
    {
        var turnstile = (await settingsProvider.GetAsync(ct)).Turnstile;
        var builtIn = string.Equals(turnstile.SiteKey?.Trim(), TurnstileSettings.DefaultSiteKey, StringComparison.Ordinal);
        var secret = turnstile.SecretKey?.Trim();
        if (string.IsNullOrWhiteSpace(secret)) return new(false, builtIn, "not_configured", null, null, 0);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var form = new List<KeyValuePair<string, string>>
            {
                new("secret", secret),
                new("response", "oet-diagnostic-token-that-is-not-valid"),
            };
            using var response = await httpClientFactory.CreateClient(HttpClientName).PostAsync("turnstile/v0/siteverify", new FormUrlEncodedContent(form), ct);
            var http = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode) return new(true, builtIn, "provider_error", $"http_{http}", http, clock.ElapsedMilliseconds);

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;
            var codes = root.TryGetProperty("error-codes", out var ec) && ec.ValueKind == JsonValueKind.Array
                ? ec.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToArray()
                : [];
            var safe = SafeProviderCodes(codes);
            var verdict = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True ? "unexpected_success"
                : codes.Any(c => c is "invalid-input-secret" or "missing-input-secret") ? "secret_rejected"
                : codes.Any(c => c is "internal-error") ? "provider_error"
                : "secret_accepted";
            return new(true, builtIn, verdict, safe, http, clock.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(true, builtIn, "unreachable", "timeout", null, clock.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return new(true, builtIn, "unreachable", "network_error", null, clock.ElapsedMilliseconds);
        }
    }

    /// <summary>Reduces the provider's error codes to short lowercase identifiers (letters, digits, dash, underscore) so the list is safe to store.</summary>
    internal static string? SafeProviderCodes(IEnumerable<string> codes)
    {
        var safe = codes
            .Select(c => (c ?? string.Empty).Trim().ToLowerInvariant())
            .Where(c => c.Length is > 0 and <= 40 && c.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            .Distinct(StringComparer.Ordinal)
            .Take(4)
            .ToArray();
        return safe.Length == 0 ? null : string.Join(',', safe);
    }

    private static string SafeHostname(string? hostname)
        => string.IsNullOrWhiteSpace(hostname) || hostname.Length > 100 || !hostname.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-')
            ? "(unreadable)"
            : hostname.ToLowerInvariant();

    private static bool HostnameAllowed(string? hostname)
    {
        if (string.IsNullOrWhiteSpace(hostname)) return false;
        var host = hostname.Trim().ToLowerInvariant();
        foreach (var allowed in Tunables.TurnstileAllowedHostnames.Value)
        {
            var a = allowed.Trim().ToLowerInvariant();
            if (a.Length == 0) continue;
            if (host == a || host.EndsWith("." + a, StringComparison.Ordinal)) return true;
        }
        return false;
    }
}

/// <summary>
/// Endpoint filter: refuses the request unless a valid Turnstile token came with it in the <c>X-Turnstile-Token</c> header. Applied to
/// the endpoint itself, so a direct API call without the widget is refused exactly like a browser one. When Turnstile is not
/// configured or is switched off for the surface it does nothing.
/// </summary>
public sealed class TurnstileEndpointFilter(string surface, string action, bool failOpenWhenProviderDown) : IEndpointFilter
{
    public const string HeaderName = "X-Turnstile-Token";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var verifier = http.RequestServices.GetRequiredService<ITurnstileVerifier>();
        if (!await verifier.IsEnforcedAsync(surface, http.RequestAborted)) return await next(context);

        var token = http.Request.Headers[HeaderName].ToString();
        var result = await verifier.VerifyAsync(surface, token, action, http.Connection.RemoteIpAddress?.ToString(), http.RequestAborted);
        if (result.Passed) return await next(context);

        var failOpen = failOpenWhenProviderDown && (surface != TurnstileSurfaces.SignUp || Tunables.TurnstileSignUpFailOpen.Value);
        if (result.Code == "provider_unavailable" && failOpen) return await next(context);

        throw Refusal(result.Code);
    }

    /// <summary>The candidate-facing refusal for a failed check. Messages never name the provider, a token or a secret.</summary>
    public static ApiException Refusal(string? code) => code switch
    {
        "provider_unavailable" => ApiException.ServiceUnavailable("turnstile_unavailable",
            "We could not complete the security check just now. Please try again in a moment."),
        "expired_or_replayed" => ApiException.Validation("turnstile_expired",
            "The security check expired. Please complete it again and retry."),
        "missing_token" => ApiException.Validation("turnstile_required",
            "Please complete the security check and try again."),
        _ => ApiException.Validation("turnstile_failed",
            "The security check could not be verified. Please complete it again and retry."),
    };
}

public static class TurnstileEndpointExtensions
{
    public static RouteHandlerBuilder RequireTurnstile(this RouteHandlerBuilder builder, string surface, string action, bool failOpenWhenProviderDown = false)
        => builder.AddEndpointFilter(new TurnstileEndpointFilter(surface, action, failOpenWhenProviderDown));
}

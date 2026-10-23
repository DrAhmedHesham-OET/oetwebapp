using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>
/// The outcome of asking a Codex sidecar to prove that one access token authenticates a call.
/// <see cref="Status"/>: ok (the token served a real call), quota (the token authenticated but the account is at its
/// limit), rejected (the token was refused), busy (the account's lane was full, nothing was learned), outdated_sidecar
/// (the container still runs an image that cannot use a token), unreachable (no usable answer).
/// </summary>
public sealed record CodexTokenCheckResult(
    string Status, bool Accepted, string? Message, string? Credential, string? Model, int? DurationMs)
{
    public static CodexTokenCheckResult Fail(string status, string message)
        => new(status, false, message, null, null, null);
}

public interface ICodexSidecarCredentialChecker
{
    /// <summary>One tiny real call through the account's sidecar on <paramref name="token"/> alone (no stored-login
    /// fallback). On-demand and admin-only (owner directive 2026-10-21): it runs when an admin saves or verifies a token,
    /// never on a schedule and never in CI. It costs a few output tokens of the account's subscription.</summary>
    Task<CodexTokenCheckResult> CheckAsync(string providerCode, string token, CancellationToken ct);

    /// <summary>One tiny real call through the SAME dispatch path a live grade uses (<c>RegistryBackedProvider</c>, which
    /// attaches the saved token), reporting which credential the sidecar says served it. Status: ok (the token served
    /// it), fell_back (the token was refused and the stored login served it), no_token_sent, inactive, busy, error.
    /// Admin click only, like <see cref="CheckAsync"/>.</summary>
    Task<CodexTokenCheckResult> CheckViaRouteAsync(string providerCode, CancellationToken ct);
}

public sealed class CodexSidecarCredentialChecker(
    IServiceScopeFactory scopes,
    IHttpClientFactory httpClientFactory,
    ILogger<CodexSidecarCredentialChecker> logger) : ICodexSidecarCredentialChecker
{
    // The sidecar serialises every request on its own lane, so a check can wait behind a running grade.
    // Below the ~120 s edge read limit, so the admin sees our own answer rather than a gateway timeout.
    private static TimeSpan CheckTimeout => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiProbeSidecarCredentialSeconds.Value);

    public async Task<CodexTokenCheckResult> CheckAsync(string providerCode, string token, CancellationToken ct)
    {
        string? baseUrl;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();
            baseUrl = await db.AiProviders.AsNoTracking().Where(p => p.Code == code).Select(p => p.BaseUrl).FirstOrDefaultAsync(ct);
        }

        if (string.IsNullOrWhiteSpace(baseUrl))
            return CodexTokenCheckResult.Fail("unreachable", "The Codex provider row has no base URL.");
        var unsafeReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
        if (unsafeReason is not null
            || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || !AiProviderConnectionTester.IsInternalAiHost(uri.Host))
        {
            // The token is only ever sent to an allow-listed INTERNAL sidecar host.
            return CodexTokenCheckResult.Fail("unreachable", unsafeReason ?? "The Codex provider row does not point at an internal sidecar host.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(CheckTimeout);
        try
        {
            using var client = httpClientFactory.CreateClient("AiRegistryClient");
            client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/credential/check");
            request.Headers.TryAddWithoutValidation(WritingSubscriptionProviderDefaults.AccessTokenHeaderName, token);
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request, linked.Token);
            var body = await response.Content.ReadAsStringAsync(linked.Token);
            return Classify(response.StatusCode, body, token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return CodexTokenCheckResult.Fail("busy", "The account's lane did not answer within 100 seconds (a grade may be running). Try again in a minute.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Codex sidecar credential check could not reach {Provider}.", providerCode);
            return CodexTokenCheckResult.Fail("unreachable", "The Codex sidecar container could not be reached.");
        }
    }

    public async Task<CodexTokenCheckResult> CheckViaRouteAsync(string providerCode, CancellationToken ct)
    {
        var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();
        await using var scope = scopes.CreateAsyncScope();
        var registry = scope.ServiceProvider.GetRequiredService<IAiProviderRegistry>();
        var row = await registry.FindByCodeAsync(code, ct);
        if (row is null)
            return CodexTokenCheckResult.Fail("inactive", "The provider row is inactive, so no live call is routed to it. Enable it on AI Providers first.");
        var provider = scope.ServiceProvider.GetServices<IAiModelProvider>().OfType<RegistryBackedProvider>().FirstOrDefault();
        if (provider is null)
            return CodexTokenCheckResult.Fail("error", "The registry-backed AI provider is not registered.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(CheckTimeout);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var completion = await provider.CompleteAsync(new AiProviderRequest
            {
                ProviderCode = code,
                Model = row.DefaultModel,
                SystemPrompt = "This is a connectivity check.",
                UserPrompt = "Reply with the single word OK.",
                MaxTokens = 64,
            }, linked.Token);
            var ms = (int)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return completion.ServedCredential switch
            {
                WritingSubscriptionProviderDefaults.CredentialAccessToken => new CodexTokenCheckResult(
                    "ok", true, null, WritingSubscriptionProviderDefaults.CredentialAccessToken, completion.ServedModel ?? row.DefaultModel, ms),
                WritingSubscriptionProviderDefaults.CredentialStoredLogin => CodexTokenCheckResult.Fail(
                    "fell_back", "On the live route the token was refused and the stored login served the call. Paste a new token."),
                _ => CodexTokenCheckResult.Fail(
                    "no_token_sent", "The live route sent no token (it is missing or expired), or the sidecar image is old. The call itself worked."),
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return CodexTokenCheckResult.Fail("busy", "The account's lane did not answer within 100 seconds (a grade may be running). Try again in a minute.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Codex live-route check failed for {Provider}.", code);
            var message = ex.Message.Length <= 300 ? ex.Message : ex.Message[..300];
            return CodexTokenCheckResult.Fail("error", message);
        }
    }

    internal static CodexTokenCheckResult Classify(HttpStatusCode status, string body, string token)
    {
        string? errorMessage = null;
        string? credential = null;
        string? model = null;
        int? durationMs = null;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                {
                    errorMessage = error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                }

                credential = root.TryGetProperty("credential", out var cr) && cr.ValueKind == JsonValueKind.String ? cr.GetString() : null;
                model = root.TryGetProperty("model", out var mo) && mo.ValueKind == JsonValueKind.String ? mo.GetString() : null;
                durationMs = root.TryGetProperty("durationMs", out var d) && d.TryGetInt32(out var ms) ? ms : null;
            }
        }
        catch (JsonException)
        {
            // Not JSON (a proxy page, an old image): classified from the status alone.
        }

        // The sidecar already strips the token from its error text; this is the second guard.
        var message = Clean(errorMessage, token);

        switch (status)
        {
            case HttpStatusCode.OK when credential == WritingSubscriptionProviderDefaults.CredentialAccessToken:
                return new CodexTokenCheckResult("ok", true, null, credential, model, durationMs);
            case HttpStatusCode.OK:
                return CodexTokenCheckResult.Fail("outdated_sidecar",
                    "The sidecar answered with its stored login instead of the token. Roll out the current Writing AI sidecar image first.");
            case HttpStatusCode.NotFound:
                return CodexTokenCheckResult.Fail("outdated_sidecar",
                    "This sidecar image does not support access tokens yet. Roll out the current Writing AI sidecar image first.");
            case HttpStatusCode.Unauthorized:
                return CodexTokenCheckResult.Fail("rejected",
                    message ?? "Codex refused the token (invalid, expired or revoked, or this Codex CLI version does not read access tokens).");
            case HttpStatusCode.TooManyRequests:
                // Authentication passed (a quota answer comes after it): the token is good, the account is full.
                return new CodexTokenCheckResult("quota", true,
                    "The token works, but this ChatGPT account has reached its Codex usage limit right now.", WritingSubscriptionProviderDefaults.CredentialAccessToken, model, durationMs);
            case HttpStatusCode.ServiceUnavailable:
                return CodexTokenCheckResult.Fail("busy", "The account's lane is full right now. Try again in a minute.");
            default:
                return CodexTokenCheckResult.Fail("unreachable", message ?? $"The sidecar answered HTTP {(int)status}.");
        }
    }

    private static string? Clean(string? text, string token)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = text.Replace(token, "[redacted]", StringComparison.Ordinal).Trim();
        return cleaned.Length <= 300 ? cleaned : cleaned[..300];
    }
}

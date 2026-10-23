using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>
/// What the Anthropic credit probe could determine. Anthropic exposes no balance endpoint.
/// Serialized as a lowercase string: the dashboard and the report compare it to
/// 'unknown' | 'available' | 'exhausted' | 'keyinvalid' | 'keymissing' | 'ratelimited' | 'unreachable'.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum AnthropicCreditStatus
{
    /// <summary>Not probed yet this process, or the last probe could not be classified.</summary>
    Unknown = 0,
    /// <summary>A minimal request was accepted: the account has usable credit.</summary>
    Available = 1,
    /// <summary>The account answered that its credit balance is too low: credits are exhausted.</summary>
    Exhausted = 2,
    /// <summary>The stored key was rejected (401/403).</summary>
    KeyInvalid = 3,
    /// <summary>No Anthropic key is configured on the provider row or the platform.</summary>
    KeyMissing = 4,
    /// <summary>Throttled (429): the probe could not tell whether credit remains.</summary>
    RateLimited = 5,
    /// <summary>The probe call failed (network, timeout, unexpected status).</summary>
    Unreachable = 6,
}

/// <summary>
/// The best-effort result of probing the Anthropic API for credit availability.
/// <see cref="CreditAvailable"/> is the only actionable field: true = the last request was accepted,
/// false = Anthropic reported the credit balance is too low, null = unknown. This is <b>not</b> a balance:
/// Anthropic has no balance API, so the amount must always come from an operator-entered grant.
/// </summary>
public sealed record AnthropicCreditProbeResult(
    AnthropicCreditStatus Status,
    bool? CreditAvailable,
    int? HttpStatus,
    string? Detail,
    DateTimeOffset CheckedAt,
    string? Model);

public interface IAnthropicCreditProbe
{
    /// <summary>
    /// Probes the configured Anthropic key with a minimal request. Cached for
    /// <see cref="AnthropicCreditProbeOptions.CacheMinutes"/>; pass <paramref name="force"/> to ignore the cache.
    /// Never called on the grading path.
    /// </summary>
    Task<AnthropicCreditProbeResult> ProbeAsync(bool force, CancellationToken ct);

    /// <summary>The last cached result, or null when nothing has been probed this process.</summary>
    AnthropicCreditProbeResult? LastResult { get; }
}

public sealed class AnthropicCreditProbeOptions
{
    public const string SectionName = "AiPipeline:CreditProbe";

    /// <summary>The named HttpClient this probe uses (registered with a 30 s timeout).</summary>
    public const string DefaultHttpClientName = "AnthropicCreditProbe";

    /// <summary>Provider row whose key is used. Defaults to the paid Anthropic API row.</summary>
    public string ProviderCode { get; set; } = "anthropic";

    /// <summary>How long a probe result is reused before a new one is taken.</summary>
    public int CacheMinutes { get; set; } = 360;

    public string HttpClientName { get; set; } = DefaultHttpClientName;
}

/// <summary>
/// Sends one tiny <c>POST /v1/messages</c> (max_tokens 1) with the configured Anthropic key and classifies the
/// answer. It costs a negligible amount when it succeeds and is run only from the admin page or the daily
/// report — never from a grading run. Because Anthropic publishes no credit-balance API, the result can only
/// say available / exhausted / unknown, never an amount; the dashboard and the report label it accordingly.
/// </summary>
public sealed class AnthropicCreditProbe(
    LearnerDbContext db,
    IAiProviderRegistry registry,
    IHttpClientFactory httpClientFactory,
    Microsoft.Extensions.Options.IOptions<AnthropicCreditProbeOptions> options,
    TimeProvider clock,
    ILogger<AnthropicCreditProbe> logger) : IAnthropicCreditProbe
{
    private static readonly object Gate = new();
    private static AnthropicCreditProbeResult? _cached;
    private static DateTimeOffset _cachedAt;

    public AnthropicCreditProbeResult? LastResult
    {
        get { lock (Gate) return _cached; }
    }

    public async Task<AnthropicCreditProbeResult> ProbeAsync(bool force, CancellationToken ct)
    {
        var o = options.Value;
        var now = clock.GetUtcNow();
        lock (Gate)
        {
            if (!force && _cached is { } hit && now - _cachedAt < TimeSpan.FromMinutes(Math.Max(1, OetLearner.Api.Services.TunableConfig.Tunables.AiProbeCreditCacheMinutes.Value)))
                return hit;
        }

        var result = await RunAsync(o, now, ct);
        lock (Gate)
        {
            _cached = result;
            _cachedAt = now;
        }
        return result;
    }

    private async Task<AnthropicCreditProbeResult> RunAsync(AnthropicCreditProbeOptions o, DateTimeOffset now, CancellationToken ct)
    {
        AnthropicCreditProbeResult Fail(AnthropicCreditStatus status, string detail, int? http = null, string? model = null)
            => new(status, null, http, detail, now, model);

        try
        {
            var row = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == o.ProviderCode, ct);
            if (row is null)
                return Fail(AnthropicCreditStatus.KeyMissing, $"Provider '{o.ProviderCode}' is not configured.");

            var key = await registry.GetPlatformKeyAsync(o.ProviderCode, ct);
            if (string.IsNullOrWhiteSpace(key))
                return Fail(AnthropicCreditStatus.KeyMissing, $"No API key is configured for '{o.ProviderCode}'.");

            var model = string.IsNullOrWhiteSpace(row.DefaultModel) ? AiPipelineDefaults.ClaudeModel : row.DefaultModel!;
            var baseUrl = string.IsNullOrWhiteSpace(row.BaseUrl) ? "https://api.anthropic.com" : row.BaseUrl!.TrimEnd('/');
            var url = $"{baseUrl}/v1/messages";

            var client = httpClientFactory.CreateClient(o.HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("x-api-key", key);
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            request.Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    model,
                    max_tokens = 1,
                    messages = new[] { new { role = "user", content = "ping" } },
                }),
                System.Text.Encoding.UTF8,
                "application/json");

            using var response = await client.SendAsync(request, ct);
            var status = (int)response.StatusCode;
            var body = await response.Content.ReadAsStringAsync(ct);
            var lower = body.ToLowerInvariant();

            if (response.IsSuccessStatusCode)
                return new AnthropicCreditProbeResult(AnthropicCreditStatus.Available, true, status, null, now, model);

            if (status is 401 or 403)
                return Fail(AnthropicCreditStatus.KeyInvalid, "The stored Anthropic key was rejected.", status, model);

            if (status == 402 || lower.Contains("credit balance is too low") || lower.Contains("insufficient credit") || lower.Contains("credit_balance"))
                return new AnthropicCreditProbeResult(AnthropicCreditStatus.Exhausted, false, status,
                    "Anthropic reported the credit balance is too low.", now, model);

            if (status == 429)
                return Fail(AnthropicCreditStatus.RateLimited, "Anthropic is throttling the key; credit state is unknown.", status, model);

            return Fail(AnthropicCreditStatus.Unknown, $"Unexpected response ({status}).", status, model);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(AnthropicCreditStatus.Unreachable, "The probe timed out.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Anthropic credit probe failed.");
            return Fail(AnthropicCreditStatus.Unreachable, "The probe could not reach Anthropic.");
        }
    }
}

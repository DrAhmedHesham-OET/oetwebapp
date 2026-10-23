using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>
/// The outcome of asking a Claude Max sidecar to prove that ONE model id (at one effort) is really served
/// by that account's subscription.
/// <see cref="Status"/>: ok (the model answered), unsupported_model (the CLI refused that model id),
/// empty (the model answered with nothing), quota (the account is at its limit), auth (the login is dead),
/// busy (the account's lane was full, nothing was learned), outdated_sidecar (the container runs an image
/// without the model check), unreachable (no usable answer), error.
/// </summary>
public sealed record ClaudeModelProbeResult(
    string Status,
    bool Accepted,
    string? Message,
    string? Model,
    string? ServedModel,
    string? Effort,
    int? DurationMs,
    string? Reply)
{
    public static ClaudeModelProbeResult Fail(string status, string message)
        => new(status, false, message, null, null, null, null, null);
}

public interface IClaudeSidecarModelProbe
{
    /// <summary>One tiny real call through the account's sidecar on the named model. On-demand and
    /// admin-only (owner directive 2026-10-21): it runs when an admin clicks it, never on a schedule and
    /// never in CI. It costs a few output tokens of the account's subscription.</summary>
    Task<ClaudeModelProbeResult> CheckAsync(string providerCode, string model, string? effort, CancellationToken ct);
}

public sealed class ClaudeSidecarModelProbe(
    IServiceScopeFactory scopes,
    IHttpClientFactory httpClientFactory,
    ILogger<ClaudeSidecarModelProbe> logger) : IClaudeSidecarModelProbe
{
    // The sidecar serialises every request on its own lane, so a probe can wait behind a running grade.
    // Below the ~120 s edge read limit, so the admin sees our own answer rather than a gateway timeout.
    private static TimeSpan ProbeTimeout => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiProbeSidecarModelSeconds.Value);

    private const int MaxModelChars = 128;

    public async Task<ClaudeModelProbeResult> CheckAsync(string providerCode, string model, string? effort, CancellationToken ct)
    {
        var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();

        var resolvedEffort = AiPipelineEffort.Normalise(effort);
        if (!string.IsNullOrWhiteSpace(effort) && resolvedEffort is null)
        {
            return ClaudeModelProbeResult.Fail("invalid_effort",
                $"'{effort}' is not a reasoning effort. Use one of: {string.Join(", ", AiPipelineEffort.Allowed)}.");
        }

        string? baseUrl;
        string? defaultModel;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var row = await db.AiProviders.AsNoTracking()
                .Where(p => p.Code == code)
                .Select(p => new { p.BaseUrl, p.DefaultModel })
                .FirstOrDefaultAsync(ct);
            baseUrl = row?.BaseUrl;
            defaultModel = row?.DefaultModel;
        }

        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return ClaudeModelProbeResult.Fail("unreachable", "The provider row has no base URL.");
        }

        // A blank model means "the model this row really uses"; the owner can name any other id to test it.
        var wanted = string.IsNullOrWhiteSpace(model)
            ? (defaultModel ?? string.Empty).Trim()
            : model.Trim();
        if (wanted.Length == 0 || wanted.Length > MaxModelChars || wanted.Any(char.IsControl))
        {
            return ClaudeModelProbeResult.Fail("invalid_model", "Enter a model id (for example claude-haiku-5-5).");
        }

        var unsafeReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
        if (unsafeReason is not null
            || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || !AiProviderConnectionTester.IsInternalAiHost(uri.Host))
        {
            // The probe only ever talks to an allow-listed INTERNAL sidecar host.
            return ClaudeModelProbeResult.Fail("unreachable",
                unsafeReason ?? "The provider row does not point at an internal sidecar host.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(ProbeTimeout);
        try
        {
            using var client = httpClientFactory.CreateClient("AiRegistryClient");
            client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
            var payload = JsonSerializer.Serialize(new
            {
                model = wanted,
                effort = resolvedEffort,
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/model/check")
            {
                Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json"),
            };
            using var response = await client.SendAsync(request, linked.Token);
            var body = await response.Content.ReadAsStringAsync(linked.Token);
            return Classify(response.StatusCode, body, wanted, resolvedEffort);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ClaudeModelProbeResult.Fail("busy",
                "The account's lane did not answer within 100 seconds (a grade may be running). Try again in a minute.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Claude sidecar model probe could not reach {Provider}.", code);
            return ClaudeModelProbeResult.Fail("unreachable", "The sidecar container could not be reached.");
        }
    }

    internal static ClaudeModelProbeResult Classify(
        HttpStatusCode status, string body, string model, string? effort)
    {
        string? message = null;
        string? statusText = null;
        string? servedModel = null;
        string? reply = null;
        int? durationMs = null;
        string? usedEffort = effort;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString();
                if (root.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String) statusText = s.GetString();
                if (root.TryGetProperty("servedModel", out var sm) && sm.ValueKind == JsonValueKind.String) servedModel = sm.GetString();
                if (root.TryGetProperty("reply", out var r) && r.ValueKind == JsonValueKind.String) reply = r.GetString();
                // The effort the sidecar really used (it answers with its own pinned effort when the request named none).
                if (root.TryGetProperty("effort", out var ef) && ef.ValueKind == JsonValueKind.String) usedEffort = ef.GetString();
                if (root.TryGetProperty("durationMs", out var d) && d.TryGetInt32(out var ms)) durationMs = ms;
                if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
                    && err.TryGetProperty("message", out var em) && em.ValueKind == JsonValueKind.String)
                {
                    message = em.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON (a proxy page, an old image): classified from the status alone.
        }

        switch (status)
        {
            case HttpStatusCode.OK when statusText == "ok":
                return new ClaudeModelProbeResult("ok", true, null, model, servedModel ?? model, usedEffort, durationMs, reply);
            case HttpStatusCode.OK when statusText == "unsupported_model":
                return new ClaudeModelProbeResult("unsupported_model", false,
                    message ?? $"The subscription refused '{model}'. It is not available on this account's plan.",
                    model, servedModel, usedEffort, durationMs, null);
            case HttpStatusCode.OK when statusText == "empty":
                return new ClaudeModelProbeResult("empty", false,
                    message ?? $"'{model}' answered with nothing at effort {usedEffort ?? AiPipelineEffort.Default}.",
                    model, servedModel, usedEffort, durationMs, null);
            case HttpStatusCode.NotFound:
                return ClaudeModelProbeResult.Fail("outdated_sidecar",
                    "This sidecar image does not support the model check yet. Roll out the current Writing AI sidecar image first.");
            case HttpStatusCode.Unauthorized:
                return ClaudeModelProbeResult.Fail("auth",
                    message ?? "The account's Claude login is expired. Sign the sidecar in again.");
            case HttpStatusCode.TooManyRequests:
                return ClaudeModelProbeResult.Fail("quota",
                    message ?? "The account is at its Claude usage limit right now, so the model could not be tested.");
            case HttpStatusCode.ServiceUnavailable:
                return ClaudeModelProbeResult.Fail("busy", "The account's lane is full right now. Try again in a minute.");
            case HttpStatusCode.OK:
                return new ClaudeModelProbeResult(statusText ?? "error", false,
                    message ?? "The sidecar did not answer the model check in the expected shape.",
                    model, servedModel, usedEffort, durationMs, null);
            default:
                return ClaudeModelProbeResult.Fail("unreachable",
                    message ?? $"The sidecar answered HTTP {(int)status}.");
        }
    }
}

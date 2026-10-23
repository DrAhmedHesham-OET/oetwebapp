namespace OetLearner.Api.Services.AccessActivation;

/// <summary>
/// Chooses the base URL for every link in an access-confirmation e-mail.
///
/// <para>
/// The owner's official address is <see cref="OfficialBaseUrl"/>. On 20 Oct 2026 that host answered
/// <c>/dashboard</c> with a 301 to the bare domain and then a 404 (the candidate app lives on the app host), so an e-mail
/// button pointing at it would have shown every learner a dead page. The resolver therefore PROVES the official link
/// before it is used: it requests the official dashboard URL, follows redirects, and only when the request lands on a
/// working page of the candidate app (the app host's sign-in or dashboard) does it use the official domain. Until the
/// public edge redirects <c>www/dashboard</c> to the app, links use the app host (which works, and sends a logged-out
/// learner to sign-in and back to the dashboard); the moment the redirect exists the e-mails switch by themselves.
/// </para>
///
/// <para>No tokens, no staging or temporary hosts, and no per-learner data ever go into a link.</para>
/// </summary>
public sealed class AccessConfirmationLinkResolver(
    IHttpClientFactory httpClientFactory,
    PlatformLinkService platformLinks,
    TimeProvider clock,
    ILogger<AccessConfirmationLinkResolver> logger)
{
    /// <summary>The owner's official website (decision of 20 Oct 2026).</summary>
    public const string OfficialBaseUrl = "https://www.oetwithdrhesham.co.uk";

    private static TimeSpan SuccessTtl => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.WorkerAccessLinkOkCacheMinutes.Value);
    private static TimeSpan FailureTtl => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.WorkerAccessLinkFailCacheMinutes.Value);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static (DateTimeOffset At, bool Works)? cached;

    /// <summary>The candidate app host (no trailing slash). It serves every route an e-mail can link to.</summary>
    public string AppBaseUrl => platformLinks.BuildWebUrl("/").TrimEnd('/');

    /// <summary>
    /// The base URL (no trailing slash) of the "Open My Dashboard" button: the official website once its dashboard link is
    /// proven to open the candidate app, otherwise the app host. Only /dashboard is proven, so every OTHER link in an
    /// e-mail (Recalls, videos, assessments ...) always uses <see cref="AppBaseUrl"/>.
    /// </summary>
    public async Task<string> ResolveBaseUrlAsync(CancellationToken ct)
    {
        var appBase = AppBaseUrl;
        return await OfficialDashboardWorksAsync(appBase, ct) ? OfficialBaseUrl : appBase;
    }

    private async Task<bool> OfficialDashboardWorksAsync(string appBase, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (cached is { } known && now - known.At < (known.Works ? SuccessTtl : FailureTtl))
        {
            return known.Works;
        }

        await Gate.WaitAsync(ct);
        try
        {
            now = clock.GetUtcNow();
            if (cached is { } again && now - again.At < (again.Works ? SuccessTtl : FailureTtl))
            {
                return again.Works;
            }

            var works = await ProbeAsync(appBase, ct);
            cached = (now, works);
            logger.LogInformation(
                "Official dashboard link {Official}/dashboard {Result}; e-mail links use {Base}.",
                OfficialBaseUrl,
                works ? "opens the candidate app" : "does not open the candidate app yet",
                works ? OfficialBaseUrl : appBase);
            return works;
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<bool> ProbeAsync(string appBase, CancellationToken ct)
    {
        if (!Uri.TryCreate(appBase, UriKind.Absolute, out var appUri))
        {
            return false;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            var client = httpClientFactory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{OfficialBaseUrl}/dashboard");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            // Redirects are followed by the default handler: it must END on the candidate app (its sign-in page for a
            // logged-out visitor, or the dashboard itself) with a successful status.
            var landed = response.RequestMessage?.RequestUri;
            return response.IsSuccessStatusCode
                && landed is not null
                && string.Equals(landed.Host, appUri.Host, StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Official dashboard link probe failed; e-mail links use {Base}.", appBase);
            return false;
        }
    }
}

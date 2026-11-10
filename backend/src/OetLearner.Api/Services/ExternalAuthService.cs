using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Candidates;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services;

public sealed class ExternalAuthService(
    LearnerDbContext db,
    IExternalIdentityProviderClient providerClient,
    ExternalAuthTicketService ticketService,
    AuthService authService,
    IRuntimeSettingsProvider settingsProvider,
    TimeProvider timeProvider,
    AppleSignInStore appleStore,
    AppleIdentityClient appleClient)
{
    private readonly IRuntimeSettingsProvider _settingsProvider = settingsProvider;

    /// <summary>What the sign-in and sign-up screens may offer: only a provider that can really complete a sign-in.</summary>
    public async Task<IReadOnlyList<string>> GetEnabledProvidersAsync(CancellationToken cancellationToken = default)
    {
        var enabled = new List<string>();
        foreach (var provider in ExternalAuthProviders.All)
        {
            var configured = provider == ExternalAuthProviders.Apple
                ? (await appleStore.GetAsync(cancellationToken)).Configured
                : await providerClient.IsConfiguredAsync(provider, cancellationToken);
            if (configured) enabled.Add(provider);
        }

        return enabled;
    }

    public string BuildCallbackUrl(string provider) => BuildBackendCallbackUrl(NormalizeProvider(provider));

    public async Task<Uri> BuildAuthorizationRedirectAsync(
        string provider,
        string? nextPath,
        string? platform,
        string? codeChallenge = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedProvider = NormalizeProvider(provider);
        // A native app (Android, iOS, Windows, macOS) goes out to the system browser and comes back by deep link, where another
        // app on the device could catch the link. PKCE makes the returned ticket worthless without the verifier held in the app.
        var native = ExternalAuthTicketService.IsNativePlatform(platform);
        if (native && string.IsNullOrWhiteSpace(codeChallenge))
        {
            throw ApiException.Validation("external_auth_pkce_required", "Start this sign-in again from the app.");
        }

        var nonce = ExternalAuthNonce.New();
        var state = ticketService.CreateStateToken(normalizedProvider, nextPath, platform, native ? codeChallenge : null, nonce);
        if (normalizedProvider == ExternalAuthProviders.Apple)
        {
            var apple = await appleStore.GetAsync(cancellationToken);
            if (!apple.Configured)
            {
                throw ApiException.Validation("external_auth_not_configured", "The apple sign-in provider is not configured.");
            }

            return AppleIdentityClient.BuildAuthorizationUri(apple, state, BuildBackendCallbackUrl(normalizedProvider), nonce);
        }

        return providerClient.BuildAuthorizationUri(
            normalizedProvider,
            state,
            BuildBackendCallbackUrl(normalizedProvider),
            nonce);
    }

    public async Task<Uri> CompleteCallbackAsync(
        string provider,
        string? code,
        string? state,
        string? providerError,
        CancellationToken cancellationToken = default,
        string? appleUserJson = null)
    {
        var normalizedProvider = NormalizeProvider(provider);
        string? detectedPlatform = null;

        try
        {
            // Read the state first, even when the provider reports an error: a cancel or denial must still go back to the app
            // that started the sign-in, not strand the system browser on a web page.
            var stateTicket = ticketService.TryReadStateToken(normalizedProvider, state);
            detectedPlatform = stateTicket?.Platform;
            if (!string.IsNullOrWhiteSpace(providerError))
            {
                return BuildFrontendErrorRedirect(MapProviderError(providerError), detectedPlatform);
            }

            if (stateTicket is null)
            {
                throw ApiException.Validation("invalid_external_auth_state", "The external sign-in state is invalid.");
            }

            var nativeFlow = stateTicket.CodeChallenge is not null;
            var profile = normalizedProvider == ExternalAuthProviders.Apple
                ? await appleClient.ExchangeCodeAsync(
                    await appleStore.GetAsync(cancellationToken),
                    code ?? string.Empty,
                    BuildBackendCallbackUrl(normalizedProvider),
                    appleUserJson,
                    cancellationToken,
                    stateTicket.Nonce,
                    nativeFlow)
                : await providerClient.ExchangeCodeAsync(
                    normalizedProvider,
                    code ?? string.Empty,
                    BuildBackendCallbackUrl(normalizedProvider),
                    stateTicket.Nonce,
                    nativeFlow,
                    cancellationToken);

            var (linkedAccount, linkRequired) = await ResolveLinkedLearnerAccountAsync(profile, cancellationToken);
            if (linkRequired)
            {
                // The link ticket alone changes nothing: linking still needs the account's own password.
                var linkToken = ticketService.CreateRegistrationToken(
                    normalizedProvider, profile.Subject, profile.Email, profile.FirstName, profile.LastName, stateTicket.NextPath);
                return BuildFrontendLinkRedirect(linkToken, stateTicket.NextPath, detectedPlatform);
            }

            if (linkedAccount is not null)
            {
                var exchangeToken = ticketService.CreateAuthenticatedExchangeToken(
                    normalizedProvider,
                    linkedAccount.Id,
                    stateTicket.NextPath,
                    // H4 (security): propagate the provider's email_verified
                    // assertion so the eventual session creation only marks
                    // the local account verified when the provider said so.
                    profile.EmailVerified,
                    stateTicket.CodeChallenge);

                return BuildFrontendCallbackRedirect(normalizedProvider, exchangeToken, stateTicket.NextPath, detectedPlatform);
            }

            var registrationToken = ticketService.CreateRegistrationExchangeToken(
                normalizedProvider,
                profile.Subject,
                profile.Email,
                profile.FirstName,
                profile.LastName,
                stateTicket.NextPath,
                profile.EmailVerified,
                stateTicket.CodeChallenge);

            return BuildFrontendCallbackRedirect(normalizedProvider, registrationToken, stateTicket.NextPath, detectedPlatform);
        }
        catch (ApiException apiException)
        {
            return BuildFrontendErrorRedirect(apiException.ErrorCode, detectedPlatform);
        }
        catch
        {
            return BuildFrontendErrorRedirect("external_auth_failed", detectedPlatform);
        }
    }

    public async Task<ExternalAuthExchangeResponse> ExchangeAsync(
        string provider,
        ExternalAuthExchangeRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedProvider = NormalizeProvider(provider);
        var exchangeTicket = ticketService.ReadExchangeToken(normalizedProvider, request.ExchangeToken);

        // A native sign-in is redeemed only by the app that started it: it alone holds the PKCE verifier.
        if (exchangeTicket.CodeChallenge is not null
            && !ExternalAuthTicketService.CodeVerifierMatches(exchangeTicket.CodeChallenge, request.CodeVerifier))
        {
            throw ApiException.Validation("external_auth_pkce_failed", "This sign-in did not start in this app. Please start it again.");
        }

        if (string.Equals(exchangeTicket.Kind, ExternalAuthExchangeKinds.Authenticated, StringComparison.Ordinal))
        {
            var session = await authService.CompleteDirectSignInAsync(
                exchangeTicket.AccountId ?? throw new InvalidOperationException("Exchange ticket did not include an account id."),
                // H4 (security): only mark the local account email-verified
                // when the upstream provider asserted it. Facebook always
                // reports false and so never elevates verification state.
                markEmailVerified: exchangeTicket.EmailVerified,
                cancellationToken);

            return new ExternalAuthExchangeResponse(
                Status: ExternalAuthExchangeKinds.Authenticated,
                Session: session,
                Registration: null);
        }

        var registrationToken = ticketService.CreateRegistrationToken(
            normalizedProvider,
            exchangeTicket.ProviderSubject ?? throw new InvalidOperationException("Registration ticket did not include a provider subject."),
            exchangeTicket.Email ?? throw new InvalidOperationException("Registration ticket did not include an email."),
            exchangeTicket.FirstName,
            exchangeTicket.LastName,
            exchangeTicket.NextPath);

        return new ExternalAuthExchangeResponse(
            Status: ExternalAuthExchangeKinds.RegistrationRequired,
            Session: null,
            Registration: new ExternalRegistrationPromptResponse(
                registrationToken,
                normalizedProvider,
                exchangeTicket.Email!,
                exchangeTicket.FirstName,
                exchangeTicket.LastName,
                exchangeTicket.NextPath));
    }

    private async Task<(ApplicationUserAccount? Linked, bool LinkRequired)> ResolveLinkedLearnerAccountAsync(
        ExternalIdentityProfile profile,
        CancellationToken cancellationToken)
    {
        var existingLink = await db.ExternalIdentityLinks
            .Include(link => link.ApplicationUserAccount)
            .SingleOrDefaultAsync(
                link => link.Provider == profile.Provider && link.ProviderSubject == profile.Subject,
                cancellationToken);

        if (existingLink is not null)
        {
            existingLink.LastSignedInAt = timeProvider.GetUtcNow();
            existingLink.UpdatedAt = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            return (existingLink.ApplicationUserAccount, false);
        }

        var normalizedEmail = profile.Email.Trim().ToUpperInvariant();
        var existingAccount = await db.ApplicationUserAccounts
            .SingleOrDefaultAsync(account => account.NormalizedEmail == normalizedEmail, cancellationToken);
        if (existingAccount is null)
        {
            return (null, false);
        }

        if (!string.Equals(existingAccount.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal))
        {
            throw ApiException.Forbidden(
                "external_auth_role_not_supported",
                "External sign-in is available for learner self-service accounts only.");
        }

        var learner = await db.Users
            .SingleOrDefaultAsync(user => user.AuthAccountId == existingAccount.Id, cancellationToken);
        if (existingAccount.DeletedAt is not null || learner is null || !string.Equals(learner.AccountStatus, "active", StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.Forbidden("account_suspended", "This account is not available for external sign-in.");
        }

        // Owner brief 6 Nov 2026: an existing account is never merged on the email alone, even a provider-verified one.
        // The candidate proves control with the account's password, and the link is written at that sign-in.
        return (null, true);
    }

    private string BuildBackendCallbackUrl(string provider)
        => $"{ResolvePublicWebBaseUrl()}/api/backend/v1/auth/external/{provider}/callback";

    // Where the system browser sends the user back to: the Windows/macOS shell (oet-prep://), the Android/iOS app (oet-prep://open, the
    // host the Android intent filter already claims), or the website. Every return is a one-time ticket that PKCE ties to the app.
    private string ResolveReturnBaseUrl(string? platform)
        => platform switch
        {
            "desktop" => "oet-prep://",
            "mobile" => "oet-prep://open",
            _ => ResolvePublicWebBaseUrl(),
        };

    // Provider cancel/deny codes (Google access_denied, Apple user_cancelled_authorize) mean "the person backed out"; anything else is a failure.
    private static string MapProviderError(string providerError)
        => providerError.Trim().ToLowerInvariant() switch
        {
            "access_denied" or "user_cancelled_login" or "user_cancelled_authorize" or "user_denied" or "cancelled" => "external_auth_cancelled",
            _ => "external_auth_failed",
        };

    private Uri BuildFrontendCallbackRedirect(string provider, string exchangeToken, string? nextPath, string? platform)
    {
        var baseUrl = ResolveReturnBaseUrl(platform);
        // Security (H11): the exchange token is a short-lived, single-use, Data-Protection-encrypted
        // ticket, but placing it in the query string leaks it via Referer headers, browser history,
        // and upstream proxy/server access logs. Moving it into the URL fragment (#) keeps the token
        // client-side only: fragments are NEVER sent to servers and are stripped from Referer.
        // The frontend callback page reads the fragment, immediately clears it via history.replaceState,
        // then exchanges it for a session. Desktop (oet-prep://) and mobile shells preserve fragments
        // natively, so no shell changes are required.
        var callbackUrl = $"{baseUrl}/auth/callback/{provider}";
        if (!string.IsNullOrWhiteSpace(nextPath))
        {
            callbackUrl += $"?next={Uri.EscapeDataString(nextPath)}";
        }
        callbackUrl += $"#token={Uri.EscapeDataString(exchangeToken)}";

        return new Uri(callbackUrl);
    }

    private Uri BuildFrontendLinkRedirect(string linkToken, string? nextPath, string? platform)
    {
        var baseUrl = ResolveReturnBaseUrl(platform);
        var url = $"{baseUrl}/sign-in?externalError=external_auth_link_required";
        if (!string.IsNullOrWhiteSpace(nextPath))
        {
            url += $"&next={Uri.EscapeDataString(nextPath)}";
        }

        // In the fragment for the same reason as the exchange token: never sent to a server, never in a Referer.
        return new Uri($"{url}#link={Uri.EscapeDataString(linkToken)}");
    }

    private Uri BuildFrontendErrorRedirect(string errorCode, string? platform = null)
    {
        var baseUrl = ResolveReturnBaseUrl(platform);
        return new($"{baseUrl}/sign-in?externalError={Uri.EscapeDataString(errorCode)}");
    }

    private string ResolvePublicWebBaseUrl()
    {
        // These URI helpers are synchronous by contract. Use only the atomic
        // last-known DB-over-env snapshot; never block on settings I/O.
        var configured = _settingsProvider.CurrentSnapshot?.Effective.Platform.PublicWebBaseUrl;
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw ApiException.Validation(
                "external_auth_web_url_missing",
                "Platform:PublicWebBaseUrl must be configured for external authentication.");
        }

        return configured.TrimEnd('/');
    }

    private static string NormalizeProvider(string provider)
    {
        var normalized = provider.Trim().ToLowerInvariant();
        if (!ExternalAuthProviders.All.Contains(normalized, StringComparer.Ordinal))
        {
            throw ApiException.Validation("unsupported_external_provider", $"Unsupported external auth provider '{provider}'.");
        }

        return normalized;
    }
}

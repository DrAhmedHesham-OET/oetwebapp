using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Security;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/v1/auth");

        auth.MapPost("/register", async (RegisterRequest request, AuthService service, CancellationToken ct)
                => Results.Ok(await service.RegisterLearnerAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce")
            // Cloudflare being slow or down must never stop a new learner registering (admin switch security.turnstile_signup_fail_open).
            .RequireTurnstile(TurnstileSurfaces.SignUp, "register", failOpenWhenProviderDown: true);

        // Public, secret-free: the browser needs to know whether (and with which site key) to show the Turnstile widget.
        auth.MapGet("/turnstile-config", async (ITurnstileVerifier turnstile, Services.Settings.IRuntimeSettingsProvider settings, CancellationToken ct) =>
            {
                var cfg = (await settings.GetAsync(ct)).Turnstile;
                var configured = cfg.IsConfigured;
                return Results.Ok(new
                {
                    enabled = configured && Services.TunableConfig.Tunables.TurnstileEnforced.Value,
                    siteKey = configured ? cfg.SiteKey : null,
                    signUp = await turnstile.IsEnforcedAsync(TurnstileSurfaces.SignUp, ct),
                    signIn = await turnstile.IsEnforcedAsync(TurnstileSurfaces.SignIn, ct),
                    trialClaim = await turnstile.IsEnforcedAsync(TurnstileSurfaces.TrialClaim, ct),
                    adsGuest = await turnstile.IsEnforcedAsync(TurnstileSurfaces.AdsGuest, ct),
                });
            })
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapGet("/catalog/signup", async (AuthService service, ExternalAuthService external, CancellationToken ct)
                => Results.Ok(await service.GetSignupCatalogAsync(ct) with { ExternalAuthProviders = await external.GetEnabledProvidersAsync(ct) }))
            .AllowAnonymous();

        auth.MapPost("/sign-in", async (PasswordSignInRequest request, HttpContext httpContext, AuthService service, CancellationToken ct) =>
            {
                try
                {
                    return Results.Ok(await service.SignInAsync(request, ct));
                }
                catch (MfaChallengeRequiredException exception)
                {
                    return Results.Json(
                        CreateMfaChallengePayload(httpContext, exception),
                        statusCode: StatusCodes.Status403Forbidden,
                        contentType: "application/problem+json");
                }
            })
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce")
            // If Cloudflare itself cannot be reached, sign-in stays open so a paid learner is never locked out; a missing or invalid token is always refused.
            .RequireTurnstile(TurnstileSurfaces.SignIn, "sign-in", failOpenWhenProviderDown: true);

        // codeChallenge: PKCE S256 challenge, required when platform is "desktop" or "mobile" (the native apps).
        auth.MapGet("/external/{provider}/start", async (string provider, string? next, string? platform, string? codeChallenge, ExternalAuthService service, CancellationToken ct)
                => Results.Redirect((await service.BuildAuthorizationRedirectAsync(provider, next, platform, codeChallenge, ct)).ToString()))
            .AllowAnonymous();

        // Apple only: it posts the code back as a form (response_mode=form_post). Nothing here reads a cookie, and the signed state
        // ticket ties the post to the sign-in we started, so the usual same-site protections are not what guards this route.
        auth.MapPost("/external/apple/callback", async (HttpContext http, ExternalAuthService service, CancellationToken ct) =>
            {
                var form = await http.Request.ReadFormAsync(ct);
                var redirect = await service.CompleteCallbackAsync(
                    ExternalAuthProviders.Apple,
                    form["code"].ToString(),
                    form["state"].ToString(),
                    form["error"].ToString(),
                    ct,
                    form["user"].ToString());
                // Browsers follow this 302 with a GET, so Apple's form is not posted again.
                return Results.Redirect(redirect.ToString(), permanent: false, preserveMethod: false);
            })
            .AllowAnonymous()
            .DisableAntiforgery()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapGet("/external/{provider}/callback", async (
                string provider,
                string? code,
                string? state,
                string? error,
                ExternalAuthService service,
                CancellationToken ct) =>
                Results.Redirect((await service.CompleteCallbackAsync(provider, code, state, error, ct)).ToString()))
            .AllowAnonymous();

        auth.MapPost("/external/{provider}/exchange", async (
                string provider,
                ExternalAuthExchangeRequest request,
                ExternalAuthService service,
                CancellationToken ct) =>
                Results.Ok(await service.ExchangeAsync(provider, request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapPost("/email/send-verification-otp", async (SendEmailOtpRequest request, HttpContext httpContext, AuthService service, CancellationToken ct) =>
            {
                httpContext.Items["otp_email"] = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
                return Results.Ok(await service.SendEmailVerificationOtpAsync(request, ct));
            })
            .AllowAnonymous()
            .RequireRateLimiting("AuthOtpSend");

        auth.MapPost("/email/verify-otp", async (VerifyEmailOtpRequest request, AuthService service, CancellationToken ct)
                => Results.Ok(await service.VerifyEmailOtpAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapPost("/forgot-password", async (ForgotPasswordRequest request, HttpContext httpContext, AuthService service, CancellationToken ct) =>
            {
                httpContext.Items["otp_email"] = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
                return Results.Ok(await service.ForgotPasswordAsync(request, ct));
            })
            .AllowAnonymous()
            .RequireRateLimiting("AuthOtpSend");

        auth.MapPost("/reset-password", async (ResetPasswordRequest request, AuthService service, CancellationToken ct) =>
            {
                await service.ResetPasswordAsync(request, ct);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        // Body is optional: first-time enrolment sends nothing (or {}). Replacing an
        // already-enabled authenticator must carry the current password plus a current
        // authenticator code or an unused recovery code (hardened re-enrolment).
        auth.MapPost("/mfa/authenticator/begin", async (
                ClaimsPrincipal user,
                [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AuthenticatorReenrolmentRequest? request,
                AuthService service,
                CancellationToken ct)
                => Results.Ok(await service.BeginAuthenticatorSetupAsync(user, request?.Password, request?.Code, request?.RecoveryCode, ct)))
            .RequireAuthorization()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapPost("/mfa/authenticator/confirm", async (ClaimsPrincipal user, ConfirmAuthenticatorSetupRequest request, AuthService service, CancellationToken ct)
                => Results.Ok(await service.ConfirmAuthenticatorSetupAsync(user, request, ct)))
            .RequireAuthorization();

        auth.MapPost("/mfa/challenge", async (MfaChallengeRequest request, AuthService service, CancellationToken ct)
                => Results.Ok(await service.CompleteMfaChallengeAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapPost("/mfa/recovery", async (MfaChallengeRequest request, AuthService service, CancellationToken ct)
                => Results.Ok(await service.CompleteRecoveryChallengeAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapPost("/device/select-replacement", async (DeviceReplacementSelectRequest request, AuthService service, CancellationToken ct) =>
            {
                var boundToken = await service.SelectReplacementDeviceAsync(request.ChallengeToken, request.SelectedTrustedDeviceId, ct);
                return Results.Ok(new { challengeToken = boundToken });
            })
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapPost("/device/send-otp", async (DeviceOtpSendRequest request, HttpContext httpContext, AuthService service, CancellationToken ct)
                => Results.Ok(await service.SendDeviceVerificationOtpAsync(request.ChallengeToken, ct, request.RecaptchaToken)))
            .AllowAnonymous()
            .RequireRateLimiting("AuthOtpSend");

        auth.MapPost("/device/verify", async (DeviceOtpVerifyRequest request, AuthService service, CancellationToken ct)
                => Results.Ok(await service.CompleteDeviceVerificationAsync(request.ChallengeToken, request.Code, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        auth.MapGet("/me", async (ClaimsPrincipal user, AuthService service, CancellationToken ct)
                => Results.Ok(await service.GetCurrentUserAsync(user, ct)))
            .RequireAuthorization();

        auth.MapPost("/refresh", async (
                [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshTokenRequest? request,
                HttpContext httpContext,
                CookieBackedAuthCsrfGuard csrfGuard,
                AuthService service,
                CancellationToken ct) =>
            {
                var safeRequest = request ?? new RefreshTokenRequest(null);
                csrfGuard.ValidateCookieBackedAuthMutation(httpContext, safeRequest.RefreshToken);
                return Results.Ok(await service.RefreshAsync(safeRequest, ct));
            })
            .AllowAnonymous()
            .RequireRateLimiting("AuthRefresh");

        auth.MapPost("/sign-out", async (
                [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SignOutRequest? request,
                HttpContext httpContext,
                CookieBackedAuthCsrfGuard csrfGuard,
                AuthService service,
                CancellationToken ct) =>
            {
                var safeRequest = request ?? new SignOutRequest(null);
                csrfGuard.ValidateCookieBackedAuthMutation(httpContext, safeRequest.RefreshToken);
                await service.SignOutAsync(safeRequest, ct);
                // The session-family revocation above already kills any Owner Agent Console
                // unlock ticket bound to it; also drop the unlock cookie from this browser.
                OwnerAgentUnlockCookie.Clear(httpContext);
                return Results.NoContent();
            })
            .AllowAnonymous()
            // M4 (security): even though sign-out is idempotent, it is an
            // anonymous refresh-token probe without a limit. Reuse the same
            // bruteforce bucket so attackers cannot mass-probe token hashes.
            .RequireRateLimiting("AuthBruteforce");

        auth.MapPost("/account/delete", async (ClaimsPrincipal user, DeleteAccountRequest request, AuthService service, CancellationToken ct) =>
            {
                await service.DeleteAccountAsync(user, request, ct);
                return Results.NoContent();
            })
            .RequireAuthorization("LearnerOnly")
            .WithName("DeleteAccount")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesValidationProblem();

        auth.MapGet("/sessions", async (ClaimsPrincipal user, AuthService service, CancellationToken ct)
                => Results.Ok(await service.GetActiveSessionsAsync(user, ct)))
            .RequireAuthorization();

        auth.MapDelete("/sessions/{sessionId:guid}", async (Guid sessionId, ClaimsPrincipal user, AuthService service, CancellationToken ct) =>
            {
                await service.RevokeSessionAsync(user, sessionId, ct);
                return Results.NoContent();
            })
            .RequireAuthorization();

        auth.MapDelete("/sessions", async (ClaimsPrincipal user, AuthService service, CancellationToken ct) =>
            {
                var count = await service.RevokeAllOtherSessionsAsync(user, ct);
                return Results.Ok(new { revokedCount = count });
            })
            .RequireAuthorization();

        // Spec §3.2: the account's currently-trusted device for the sessions
        // screen. 200 with null body when none exists yet.
        auth.MapGet("/device", async (ClaimsPrincipal user, AuthService service, CancellationToken ct)
                => Results.Ok(await service.GetTrustedDeviceAsync(user, ct)))
            .RequireAuthorization();

        return app;
    }

    private static object CreateMfaChallengePayload(HttpContext context, MfaChallengeRequiredException exception)
    {
        var correlationId = context.Items.TryGetValue("CorrelationId", out var cid) ? cid as string : null;
        return new
        {
            code = "mfa_challenge_required",
            message = exception.Message,
            email = exception.Email,
            challengeToken = exception.ChallengeToken,
            retryable = false,
            correlationId
        };
    }
}

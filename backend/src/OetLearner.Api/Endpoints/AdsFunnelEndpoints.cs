using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AdsFunnel;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Ads sales funnel routes (owner spec v1.2, docs/ADS-FUNNEL-2026-12-01.md section 7). Public routes are anonymous and rate
/// limited; the code send / verify routes use the same limiters as the account email codes. Orders, payments and fulfilment
/// stay on the existing billing routes: this file adds no second order or payment system.
/// </summary>
/// <summary>The browser's Google Analytics ids, consent and (optionally) campaign keys to merge onto its own unpaid order.</summary>
public sealed record AdsAttributionStampRequest(Dictionary<string, string?>? Attribution);

public static class AdsFunnelEndpoints
{
    public static IEndpointRouteBuilder MapAdsFunnelEndpoints(this IEndpointRouteBuilder app)
    {
        var pub = app.MapGroup("/v1/public/ads").AllowAnonymous();

        // 7.1 Landing data: featured eligible products with live prices in the visitor's display currency.
        pub.MapGet("/landing", async (
                HttpContext http,
                [FromQuery] string? country,
                [FromQuery] string? tz,
                [FromQuery] string? lang,
                AdsLandingService service,
                CancellationToken ct) =>
            {
                if (!OetLearner.Api.Services.TunableConfig.Tunables.AdsPageEnabled.Value)
                {
                    throw ApiException.NotFound("ads_page_disabled", "This page is not available.");
                }
                var language = string.IsNullOrWhiteSpace(lang) ? http.Request.Headers.AcceptLanguage.ToString() : lang;
                return Results.Ok(await service.GetLandingAsync(country, tz, language, http, ct));
            })
            .RequireRateLimiting("PerUser");

        // 7.2 Signed page-load time for the bot check.
        pub.MapGet("/form-token", (AdsCheckoutService service) => Results.Ok(new { token = service.NewFormToken() }))
            .RequireRateLimiting("PerUser");

        // 7.3 Send the 6-digit code. Same reply whether or not an account exists.
        pub.MapPost("/checkout/send-code", async (AdsSendCodeRequest request, HttpContext http, AdsCheckoutService service, CancellationToken ct) =>
            {
                http.Items["otp_email"] = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
                return Results.Ok(await service.SendCodeAsync(request, ct));
            })
            .RequireRateLimiting("AuthOtpSend")
            .RequireTurnstile(OetLearner.Api.Security.TurnstileSurfaces.AdsGuest, "ads-checkout");

        // 7.4 Resend (cooldown + a cap per checkout attempt).
        pub.MapPost("/checkout/resend", async (AdsResendCodeRequest request, AdsCheckoutService service, CancellationToken ct)
                => Results.Ok(await service.ResendCodeAsync(request, ct)))
            .RequireRateLimiting("AuthOtpSend");

        // 7.5 Verify: signs in (cookies set exactly as /v1/auth/sign-in) or answers requires_sign_in.
        pub.MapPost("/checkout/verify", async (AdsVerifyCodeRequest request, AdsCheckoutService service, CancellationToken ct)
                => Results.Ok(await service.VerifyAsync(request, ct)))
            .RequireRateLimiting("AuthBruteforce");

        // 7.10 Secure email link -> session, only for a still setup-pending learner account.
        pub.MapPost("/resume-session", async (AdsResumeSessionRequest request, AdsCheckoutService service, CancellationToken ct)
                => Results.Ok(await service.ResumeSessionAsync(request, ct)))
            .RequireRateLimiting("AuthBruteforce");

        var learner = app.MapGroup("/v1").RequireAuthorization("LearnerOnly");

        // 7.7 What every payment route really charges for this order (display only).
        learner.MapGet("/billing/quote/{quoteId}/payable-options", async (string quoteId, HttpContext http, LearnerService service, CancellationToken ct)
                => Results.Ok(await service.GetPayableOptionsAsync(UserId(http), quoteId, ct)))
            .RequireRateLimiting("PerUser");

        // Closeout 11 Dec 2026: the browser re-stamps its Google Analytics ids and consent on the learner's own order just before the gateway
        // redirect (allow-listed keys only; the stored campaign is kept). Idempotent, never changes a price, a status or a payment.
        learner.MapPost("/billing/quote/{quoteId}/attribution", async (string quoteId, AdsAttributionStampRequest request, HttpContext http, LearnerService service, CancellationToken ct)
                => Results.Ok(new { stamped = await service.StampQuoteAttributionAsync(UserId(http), quoteId, request.Attribution, ct) }))
            .RequireRateLimiting("PerUser");

        // 7.9 Complete my registration (activates the orders held for it).
        learner.MapGet("/me/account-setup", async (HttpContext http, AdsAccountSetupService service, CancellationToken ct)
                => Results.Ok(await service.GetAsync(UserId(http), ct)))
            .RequireRateLimiting("PerUser");
        learner.MapPost("/me/account-setup", async (AdsAccountSetupRequest request, HttpContext http, AdsAccountSetupService service, CancellationToken ct)
                => Results.Ok(await service.CompleteAsync(UserId(http), request, ct)))
            .RequireRateLimiting("PerUser");

        // 7.12 Admin > Marketing > Ads landing page.
        var admin = app.MapGroup("/v1/admin/ads-landing")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");
        admin.MapGet("/settings", async (AdsLandingService service, CancellationToken ct)
                => Results.Ok(await service.GetSettingsAsync(ct)))
            .WithAdminRead("AdminBillingRead");
        admin.MapPut("/settings", async (AdsLandingSettingsRequest request, HttpContext http, AdsLandingService service, CancellationToken ct)
                => Results.Ok(await service.SaveSettingsAsync(
                    request,
                    UserId(http),
                    http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin",
                    ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        return app;
    }

    private static string UserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

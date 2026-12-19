using System.Security.Claims;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Security;

public static class RecordingSessionPrincipalExtensions
{
    public static bool IsRecordingSession(this ClaimsPrincipal? principal)
        => principal?.Identity?.IsAuthenticated == true
           && string.Equals(principal.FindFirstValue(RecordingSessionClaims.IsRecording), "true", StringComparison.Ordinal);

    public static Guid? GetRecordingSessionId(this ClaimsPrincipal? principal)
    {
        if (!principal.IsRecordingSession()) return null;
        var raw = principal!.FindFirstValue(RecordingSessionClaims.RecordingSessionId);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    public static bool IsRecordingSession(this HttpContext? context)
        => context?.User.IsRecordingSession() == true;

    public static Guid? GetRecordingSessionId(this HttpContext? context)
        => context?.User.GetRecordingSessionId();
}

/// <summary>
/// Enforces the recording-session boundary after authentication: blocks admin/owner/QA surfaces,
/// account switching, password/email/account-deletion/device/session management, and money/checkout mutations.
/// </summary>
public sealed class RecordingSessionGuardMiddleware(RequestDelegate next)
{
    public const string BlockedCode = "recording_session_action_blocked";
    public const string BlockedMessage = "This action is disabled during a recording session.";

    public async Task InvokeAsync(HttpContext context, ISecurityEventLogger securityEventLogger)
    {
        if (!context.User.IsRecordingSession())
        {
            await next(context);
            return;
        }

        if (!IsBlockedRequest(context.Request.Method, context.Request.Path))
        {
            await next(context);
            return;
        }

        var authAccountId = context.User.FindFirstValue("auth_account_id");
        var sessionFamilyId = Guid.TryParse(context.User.FindFirstValue("sfam"), out var sfam) ? sfam : (Guid?)null;
        var recordingSessionId = context.User.GetRecordingSessionId();

        // Log method and path only; never log query strings, headers, cookies or bodies.
        await securityEventLogger.TryLogAsync(
            authAccountId,
            SecurityEventKinds.RecordingSessionBlockedAction,
            sessionFamilyId: sessionFamilyId,
            details: new
            {
                recordingSessionId,
                method = context.Request.Method,
                path = context.Request.Path.Value,
            },
            cancellationToken: context.RequestAborted);

        context.Response.Headers.CacheControl = "no-store";
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new
        {
            code = BlockedCode,
            message = BlockedMessage,
        });
    }

    public static bool IsBlockedRequest(string method, PathString path)
    {
        var isMutation = !HttpMethods.IsGet(method)
                         && !HttpMethods.IsHead(method)
                         && !HttpMethods.IsOptions(method);

        // Admin, owner-console, QA and remote-worker surfaces are always closed, even for a recorded admin account.
        if (MatchesPrefix(path, "/v1/admin")
            || MatchesPrefix(path, "/v1/owner-agent")
            || MatchesPrefix(path, "/v1/qa")
            || MatchesPrefix(path, "/v1/remote"))
        {
            return true;
        }

        // Account switching, credentials, MFA, deletion, device/session management, and recording-session control.
        if (MatchesPrefix(path, "/v1/auth/register")
            || MatchesPrefix(path, "/v1/auth/sign-in")
            || MatchesPrefix(path, "/v1/auth/external")
            || MatchesPrefix(path, "/v1/auth/forgot-password")
            || MatchesPrefix(path, "/v1/auth/reset-password")
            || MatchesPrefix(path, "/v1/auth/email")
            || MatchesPrefix(path, "/v1/auth/mfa")
            || MatchesPrefix(path, "/v1/auth/account/delete")
            || MatchesPrefix(path, "/v1/auth/sessions")
            || MatchesPrefix(path, "/v1/auth/device")
            || MatchesPrefix(path, "/v1/device-pairing")
            || MatchesPrefix(path, "/v1/device-integrity")
            || MatchesPrefix(path, "/v1/recording-sessions"))
        {
            return true;
        }

        // Checkout and payment gateway endpoints stay closed for every method.
        if (MatchesPrefix(path, "/v1/checkout")
            || MatchesPrefix(path, "/v1/payment")
            || MatchesPrefix(path, "/v1/public/ads/checkout"))
        {
            return true;
        }

        // Billing invoice PDF downloads are excluded from recording sessions.
        if (MatchesPrefix(path, "/v1/billing/invoices")
            && path.Value is not null
            && path.Value.EndsWith("/download", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!isMutation)
        {
            return false;
        }

        // Read-only billing/credits pages remain filmable; all money, cart, subscription, freeze, affiliate and profile-contact mutations are blocked.
        if (MatchesPrefix(path, "/v1/billing")
            || MatchesPrefix(path, "/v1/cart")
            || MatchesPrefix(path, "/v1/subscriptions")
            || MatchesPrefix(path, "/v1/affiliates")
            || MatchesPrefix(path, "/v1/freeze")
            || MatchesPrefix(path, "/v1/settings/profile")
            || MatchesPrefix(path, "/v1/me/contact-details"))
        {
            return true;
        }

        return false;
    }

    private static bool MatchesPrefix(PathString path, string prefix)
        => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase);
}

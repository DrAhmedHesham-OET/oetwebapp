using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Endpoints;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// Server-side release control of the Mock Exam Centre (brief section 02). One mode drives every surface:
/// coming_soon (nothing actionable anywhere), staff_only (listed test learner accounts only) and public.
/// The learner API, the billing quote, the public catalogue, the ads page and the website all read this.
/// </summary>
public static class MockExamRelease
{
    public const string ComingSoon = "coming_soon";
    public const string StaffOnly = "staff_only";
    public const string Public = "public";

    public static string Mode
    {
        get
        {
            var value = (Tunables.MockExamsReleaseMode.Value ?? ComingSoon).Trim().ToLowerInvariant();
            return value is StaffOnly or Public ? value : ComingSoon;
        }
    }

    public static bool IsPublic => Mode == Public;

    public static bool IsStaffEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var normalized = email.Trim();
        return Tunables.MockExamsStaffEmails.Value.Any(e => string.Equals(e.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when this signed-in caller may buy and sit Mock Exams in the current mode.</summary>
    public static bool IsAllowed(ClaimsPrincipal user)
    {
        var mode = Mode;
        if (mode == Public) return true;
        if (mode != StaffOnly) return false;
        return IsStaffEmail(user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email"));
    }

    /// <summary>The same decision for a user id (billing paths that have no principal).</summary>
    public static async Task<bool> IsUserAllowedAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var mode = Mode;
        if (mode == Public) return true;
        if (mode != StaffOnly || string.IsNullOrWhiteSpace(userId)) return false;
        var email = await db.AccountsForUser(userId)
            .Where(a => a.DeletedAt == null)
            .Select(a => a.Email)
            .FirstOrDefaultAsync(ct);
        return IsStaffEmail(email);
    }

    public static ApiException ComingSoonError()
        => ApiException.NotFound("mock_exams_coming_soon", "The Mock Examination Centre is coming soon.");
}

/// <summary>Blocks every learner Mock Exam endpoint (except status) unless the release mode admits the caller.</summary>
public sealed class MockExamReleaseFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!MockExamRelease.IsAllowed(context.HttpContext.User))
        {
            return new ApiErrorResult(404, "mock_exams_coming_soon", "The Mock Examination Centre is coming soon.");
        }
        return await next(context);
    }
}

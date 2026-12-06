using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// OET 2026 catalogue endpoints — surfaces the 27-SKU portfolio to buyers
/// (public pricing matrix), to learners (add-on eligibility quote) and to
/// admins (eligibility matrix audit).
///
/// <para>All routes follow the existing v1 grouping. Auth requirements:</para>
/// <list type="bullet">
///   <item><c>GET /v1/catalog/pricing</c> — public, no auth.</item>
///   <item><c>POST /v1/billing/quote/addon</c> — learner auth required.</item>
///   <item><c>GET /admin/billing/eligibility/matrix</c> — AdminBillingRead policy.</item>
/// </list>
/// </summary>
public static class Oet2026CatalogEndpoints
{
    public static IEndpointRouteBuilder MapOet2026CatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1");

        // Public pricing matrix — anonymous access for the marketing landing page.
        v1.MapGet("/catalog/pricing", PublicCatalogPricing).AllowAnonymous();

        // Add-on eligibility quote — learner auth required.
        var billing = v1.MapGroup("/billing").RequireAuthorization();
        billing.MapPost("/quote/addon", QuoteAddonEligibility);

        // Per-user entitlement snapshot — drives dashboard module visibility +
        // add-on widget gating (Wave 4.6).
        var me = v1.MapGroup("/me").RequireAuthorization();
        me.MapGet("/entitlement-snapshot", MyEntitlementSnapshot);

        // Admin eligibility matrix.
        var admin = v1.MapGroup("/admin/billing");
        admin.MapGet("/eligibility/matrix", AdminEligibilityMatrix).RequireAuthorization("AdminBillingRead");
        // On-demand PASS/FAIL report of the approved add-on matrix against the live catalogue, and a per-learner diagnosis of
        // why an add-on was refused. Both are read-only and run only on an admin click (owner handover 2 Nov 2026).
        admin.MapPost("/eligibility/self-check", AdminAddonEligibilitySelfCheck).RequireAuthorization("AdminBillingRead");
        admin.MapGet("/eligibility/diagnose", AdminAddonEligibilityDiagnose).RequireAuthorization("AdminBillingRead");
        admin.MapGet("/portfolio/export", AdminPortfolioExport).RequireAuthorization("AdminBillingRead");
        // Re-seed catalog button (Wave 3.4).
        admin.MapPost("/catalog/seed-oet-2026", AdminReseedOet2026Catalog).WithAdminWrite("AdminBillingCatalogWrite");
        admin.MapGet("/catalog/presentation", AdminGetCatalogPresentation).RequireAuthorization("AdminBillingRead");
        // Section-scoped saves with a per-section revision check.
        admin.MapPut("/catalog/website-packages", AdminSaveWebsitePackages).WithAdminWrite("AdminBillingCatalogWrite");
        admin.MapPut("/catalog/storefront", AdminSaveStorefront).WithAdminWrite("AdminBillingCatalogWrite");
        // Package placement (sections + order) is its own live setting with its own revision.
        admin.MapPut("/catalog/placements", AdminSavePlacements).WithAdminWrite("AdminBillingCatalogWrite");
        return app;
    }

    // ── Per-user entitlement snapshot ────────────────────────────────────

    private sealed record EntitlementSnapshotResponse(
        bool HasEligibleSubscription,
        string Tier,
        string? PlanCode,
        string? ProductCategory,
        IReadOnlyList<string> EnabledModules,
        bool WritingAddonsEnabled,
        bool SpeakingAddonsEnabled,
        bool SpeakingPracticeAccessEnabled,
        bool TutorBookDiscountEnabled,
        int WritingAssessmentsRemaining,
        int SpeakingSessionsRemaining,
        int AiCreditsRemaining,
        bool TutorBookUnlocked,
        bool BasicEnglishUnlocked,
        DateTimeOffset? ExpiresAt,
        bool IsFrozen,
        bool IncludesCompanion);

    private static async Task<Ok<EntitlementSnapshotResponse>> MyEntitlementSnapshot(
        HttpContext http,
        IEffectiveEntitlementResolver resolver,
        IMockEntitlementService mockEntitlements,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var snapshot = await resolver.ResolveAsync(userId, ct);
        var enabledModules = snapshot.EnabledModules
            .Where(module => !string.Equals(module, ModuleKeys.Mocks, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var mockSummary = await mockEntitlements.SummariseAsync(userId, ct);
            if (mockSummary.Items.Any(item => item.Remaining > 0))
            {
                enabledModules.Add(ModuleKeys.Mocks);
            }
        }
        return TypedResults.Ok(new EntitlementSnapshotResponse(
            snapshot.HasEligibleSubscription,
            snapshot.Tier,
            snapshot.PlanCode,
            snapshot.ProductCategory,
            enabledModules,
            snapshot.WritingAddonsEnabled,
            snapshot.SpeakingAddonsEnabled,
            snapshot.SpeakingPracticeAccessEnabled,
            snapshot.TutorBookDiscountEnabled,
            snapshot.WritingAssessmentsRemaining,
            snapshot.SpeakingSessionsRemaining,
            snapshot.AiCreditsRemaining,
            snapshot.TutorBookUnlocked,
            snapshot.BasicEnglishUnlocked,
            snapshot.ExpiresAt,
            snapshot.IsFrozen,
            snapshot.HasCompanionEligiblePackage));
    }

    private sealed record ReseedResponse(int PlansCreated, int PlansUpdated, int AddOnsCreated, int AddOnsUpdated, int PackagesCreated, int PackagesUpdated);

    private static async Task<Results<Ok<ReseedResponse>, ApiErrorResult>> AdminReseedOet2026Catalog(
        Oet2026CatalogSeeder seeder,
        CancellationToken ct)
    {
        try
        {
            var result = await seeder.SeedAsync(ct);
            return TypedResults.Ok(new ReseedResponse(
                result.PlansCreated,
                result.PlansUpdated,
                result.AddOnsCreated,
                result.AddOnsUpdated,
                result.PackagesCreated,
                result.PackagesUpdated));
        }
        catch (Exception ex)
        {
            return new ApiErrorResult(400, "catalog_seed_failed", ApiErrorResult.SafeMessage(ex, "Catalog seed failed.")) { Exception = ex };
        }
    }

    // ── Public catalog pricing ────────────────────────────────────────────

    private sealed record PublicCatalogResponse(
        IReadOnlyList<PublicPlanRow> Plans,
        IReadOnlyList<PublicAddOnRow> AddOns,
        string Currency,
        JsonObject? Presentation = null);

    private sealed record PublicPlanRow(
        string Code,
        string Name,
        string? Description,
        decimal Price,
        decimal? OriginalPrice,
        string Currency,
        int AccessDurationDays,
        string ProductCategory,
        string Profession,
        bool WritingAddonsEnabled,
        bool SpeakingAddonsEnabled,
        bool SpeakingPracticeAccessEnabled,
        bool TutorBookDiscountEnabled,
        int BundledWritingAssessments,
        int BundledSpeakingSessions,
        int BundledAiCredits,
        bool BundledTutorBook,
        bool BundledBasicEnglish,
        IReadOnlyList<string> DashboardModules,
        int DisplayOrder,
        // Spec-aligned public id. The two standalone Speaking-session plans keep the
        // stable DB codes `speaking-1session-plan`/`speaking-2sessions-plan` (the bare
        // `speaking-1session`/`speaking-2sessions` codes belong to the add-on SKUs),
        // so the spec's bare product id is surfaced here for catalogue display/URLs
        // without a risky rename of live codes. For every other plan PublicSlug == Code.
        string PublicSlug,
        // Website practice counts (Full Course / Crash bundles, 28 Oct 2026): numbers of
        // assessments / exams on the website, not credits.
        int WebsiteWritingAssessments,
        int WebsiteSpeakingCards,
        int WebsiteListeningExams,
        int WebsiteReadingExams);

    private sealed record PublicAddOnRow(
        string Code,
        string Name,
        string? Description,
        decimal Price,
        decimal? OriginalPrice,
        string Currency,
        string AddonKind,
        string EligibilityFlag,
        int LettersGranted,
        int SessionsGranted,
        bool IsStackable,
        int DisplayOrder);

    private static async Task<Ok<PublicCatalogResponse>> PublicCatalogPricing(
        HttpContext http,
        LearnerDbContext db,
        IAddonEligibilityService addonEligibility,
        CancellationToken ct)
    {
        // Per-user (the Tutor Book add-on is eligibility gated) and admin-editable: no
        // browser, WebView or CDN may keep a copy.
        http.Response.Headers.CacheControl = "private, no-store";

        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft)
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Price)
            .ToListAsync(ct);

        var addOns = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.Status == BillingAddOnStatus.Active
                && a.RequiresEligibleParent
                && (a.EligibilityFlag == "writing_addons"
                    || a.EligibilityFlag == "speaking_addons"
                    || a.EligibilityFlag == "tutor_book_discount"))
            .OrderBy(a => a.DisplayOrder)
            .ToListAsync(ct);

        // The discounted Tutor Book is not a public offer. It is returned only
        // to an authenticated learner who currently owns an approved parent course.
        var tutorBookAddon = addOns.FirstOrDefault(a =>
            string.Equals(a.Code, "tutor-book-addon", StringComparison.OrdinalIgnoreCase));
        string? withheldAddOnCode = null;
        if (tutorBookAddon is not null)
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var eligible = !string.IsNullOrWhiteSpace(userId)
                && (await addonEligibility.ResolveAsync(userId, tutorBookAddon.Code, ct)).Eligible;
            if (!eligible)
            {
                addOns.Remove(tutorBookAddon);
                withheldAddOnCode = tutorBookAddon.Code;
            }
        }

        var planRows = plans.Select(p => new PublicPlanRow(
            p.Code,
            p.Name,
            p.Description,
            p.Price,
            p.OriginalPriceGbp,
            string.IsNullOrEmpty(p.Currency) ? "GBP" : p.Currency,
            p.AccessDurationDays,
            string.IsNullOrEmpty(p.ProductCategory) ? "standalone" : p.ProductCategory,
            string.IsNullOrEmpty(p.Profession) ? "all" : p.Profession,
            MatchesFlag(p, AddonEligibilityPolicy.WritingFlag),
            MatchesFlag(p, AddonEligibilityPolicy.SpeakingFlag),
            p.SpeakingPracticeAccessEnabled,
            MatchesFlag(p, AddonEligibilityPolicy.TutorBookFlag),
            p.BundledWritingAssessments,
            p.BundledSpeakingSessions,
            p.BundledAiCredits,
            p.BundledTutorBook,
            p.BundledBasicEnglish,
            DeserializeStringArray(p.DashboardModulesJson),
            p.DisplayOrder,
            PublicSlugForPlanCode(p.Code),
            p.WebsiteWritingAssessments,
            p.WebsiteSpeakingCards,
            p.WebsiteListeningExams,
            p.WebsiteReadingExams)).ToList();

        var addOnRows = addOns.Select(a => new PublicAddOnRow(
            a.Code,
            a.Name,
            a.Description,
            a.Price,
            a.OriginalPriceGbp,
            string.IsNullOrEmpty(a.Currency) ? "GBP" : a.Currency,
            a.AddonKind ?? string.Empty,
            a.EligibilityFlag ?? string.Empty,
            a.LettersGranted,
            a.SessionsGranted,
            a.IsStackable,
            a.DisplayOrder)).ToList();

        var presentation = await LoadPublicCatalogPresentationAsync(db, plans.Select(p => p.Code), withheldAddOnCode, ct);
        return TypedResults.Ok(new PublicCatalogResponse(planRows, addOnRows, "GBP", presentation));
    }

    // ── Add-on quote ─────────────────────────────────────────────────────

    private static string PublicSlugForPlanCode(string code)
    {
        return code is "speaking-1session-plan" or "speaking-2sessions-plan"
            ? code[..^5]
            : code;
    }

    private sealed record AddonQuoteRequest(string AddOnCode);

    private sealed record AddonQuoteResponse(
        bool Eligible,
        string AddOnCode,
        string AddOnName,
        string? AddonKind,
        string? RequiredFlag,
        IReadOnlyList<EligibleParentEnrolment> EligibleParents,
        string? Reason,
        string? RedirectSku);

    private static async Task<Ok<AddonQuoteResponse>> QuoteAddonEligibility(
        HttpContext http,
        AddonQuoteRequest request,
        IAddonEligibilityService eligibility,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("Authenticated user id is required.");

        var result = await eligibility.ResolveAsync(userId, request.AddOnCode, ct);

        var payload = new AddonQuoteResponse(
            result.Eligible,
            result.AddOnCode,
            result.AddOnName,
            result.AddonKind,
            result.RequiredFlag,
            result.EligibleParents,
            result.Reason,
            result.RedirectSku);

        // Always return 200; frontend routes on `eligible` flag.
        // This avoids losing the ineligibility payload through HTTP error plumbing.
        return TypedResults.Ok(payload);
    }

    // ── Admin eligibility matrix ─────────────────────────────────────────

    private sealed record EligibilityMatrixRow(
        string Code,
        string Name,
        string Profession,
        string ProductCategory,
        bool IsDraft,
        bool IsVisible,
        bool WritingAddonsEnabled,
        bool SpeakingAddonsEnabled,
        bool TutorBookDiscountEnabled,
        IReadOnlyList<string> EligibleAddOnCodes);

    private sealed record EligibilityMatrixResponse(IReadOnlyList<EligibilityMatrixRow> Plans);

    private static async Task<Ok<EligibilityMatrixResponse>> AdminEligibilityMatrix(
        LearnerDbContext db,
        CancellationToken ct)
    {
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status != BillingPlanStatus.Archived)
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(ct);

        var addOns = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.Status == BillingAddOnStatus.Active && a.RequiresEligibleParent)
            .Select(a => new { a.Code, a.EligibilityFlag })
            .ToListAsync(ct);

        var rows = plans.Select(p =>
        {
            var eligible = addOns
                .Where(a => MatchesFlag(p, a.EligibilityFlag))
                .Select(a => a.Code)
                .ToList();
            return new EligibilityMatrixRow(
                p.Code,
                p.Name,
                string.IsNullOrEmpty(p.Profession) ? "all" : p.Profession,
                string.IsNullOrEmpty(p.ProductCategory) ? "standalone" : p.ProductCategory,
                p.IsDraft,
                p.IsVisible,
                MatchesFlag(p, AddonEligibilityPolicy.WritingFlag),
                MatchesFlag(p, AddonEligibilityPolicy.SpeakingFlag),
                MatchesFlag(p, AddonEligibilityPolicy.TutorBookFlag),
                eligible);
        }).ToList();

        return TypedResults.Ok(new EligibilityMatrixResponse(rows));
    }

    private static async Task<Ok<AddonEligibilityReportResult>> AdminAddonEligibilitySelfCheck(
        LearnerDbContext db,
        CancellationToken ct)
        => TypedResults.Ok(await AddonEligibilityReport.RunAsync(db, ct));

    private sealed record AddonEligibilityDiagnoseResponse(
        string UserId,
        string? AddOnCode,
        bool? Eligible,
        string? Reason,
        IReadOnlyList<AddonEligibilityDiagnosisRow> Subscriptions);

    private static async Task<Results<Ok<AddonEligibilityDiagnoseResponse>, BadRequest<string>>> AdminAddonEligibilityDiagnose(
        string? userId,
        string? addOnCode,
        LearnerDbContext db,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return TypedResults.BadRequest("userId is required.");
        }

        var service = new AddonEligibilityService(db);
        var subscriptions = await service.DiagnoseAsync(userId.Trim(), ct);
        AddonEligibilityResult? result = null;
        if (!string.IsNullOrWhiteSpace(addOnCode))
        {
            result = await service.ResolveAsync(userId.Trim(), addOnCode.Trim(), ct);
        }

        return TypedResults.Ok(new AddonEligibilityDiagnoseResponse(
            userId.Trim(),
            result?.AddOnCode,
            result?.Eligible,
            result?.Reason,
            subscriptions));
    }

    // The same rule the quote and the checkout use (the approved matrix, then the stored flag), so the admin table can
    // never disagree with what a buyer is actually offered.
    private static bool MatchesFlag(BillingPlan plan, string flag)
        => AddonEligibilityService.QualifiesFor(plan, flag);

    private sealed record PortfolioExportResponse(
        DateTimeOffset GeneratedAt,
        IReadOnlyList<PortfolioExportPlan> Products,
        IReadOnlyList<PortfolioExportEnrolment> Enrolments,
        IReadOnlyList<PortfolioExportAddOnPurchase> AddOnPurchases);

    private sealed record PortfolioExportPlan(
        string Code,
        string Name,
        decimal Price,
        string Currency,
        int AccessDurationDays,
        string ProductCategory,
        string Profession,
        bool IsDraft,
        bool IsVisible,
        bool WritingAddonsEnabled,
        bool SpeakingAddonsEnabled,
        bool SpeakingPracticeAccessEnabled,
        bool TutorBookDiscountEnabled,
        int BundledWritingAssessments,
        int BundledSpeakingSessions,
        int BundledAiCredits,
        bool BundledTutorBook,
        bool BundledBasicEnglish,
        IReadOnlyList<string> DashboardModules,
        int WebsiteWritingAssessments,
        int WebsiteSpeakingCards,
        int WebsiteListeningExams,
        int WebsiteReadingExams);

    private sealed record PortfolioExportEnrolment(
        string SubscriptionId,
        string UserId,
        string? UserEmail,
        string PlanId,
        string? PlanCode,
        string? PlanName,
        SubscriptionStatus Status,
        DateTimeOffset StartedAt,
        DateTimeOffset? ExpiresAt,
        int WritingAssessmentsRemaining,
        int SpeakingSessionsRemaining,
        int AiCreditsRemaining,
        bool TutorBookUnlocked,
        bool BasicEnglishUnlocked);

    private sealed record PortfolioExportAddOnPurchase(
        string SubscriptionItemId,
        string ParentSubscriptionId,
        string UserId,
        string? UserEmail,
        string AddOnCode,
        string? AddOnName,
        int Quantity,
        string? QuoteId,
        string? CheckoutSessionId,
        DateTimeOffset AppliedAt,
        DateTimeOffset? EndsAt);

    private static async Task<Ok<PortfolioExportResponse>> AdminPortfolioExport(
        LearnerDbContext db,
        CancellationToken ct)
    {
        var planEntities = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status != BillingPlanStatus.Archived)
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(ct);
        var plans = planEntities
            .Select(p => new PortfolioExportPlan(
                p.Code,
                p.Name,
                p.Price,
                string.IsNullOrEmpty(p.Currency) ? "GBP" : p.Currency,
                p.AccessDurationDays,
                string.IsNullOrEmpty(p.ProductCategory) ? "standalone" : p.ProductCategory,
                string.IsNullOrEmpty(p.Profession) ? "all" : p.Profession,
                p.IsDraft,
                p.IsVisible,
                p.WritingAddonsEnabled,
                p.SpeakingAddonsEnabled,
                p.SpeakingPracticeAccessEnabled,
                p.TutorBookDiscountEnabled,
                p.BundledWritingAssessments,
                p.BundledSpeakingSessions,
                p.BundledAiCredits,
                p.BundledTutorBook,
                p.BundledBasicEnglish,
                DeserializeStringArray(p.DashboardModulesJson),
                p.WebsiteWritingAssessments,
                p.WebsiteSpeakingCards,
                p.WebsiteListeningExams,
                p.WebsiteReadingExams))
            .ToList();

        var planCodes = planEntities.Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var planIds = planEntities.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var planLookup = planEntities
            .SelectMany(plan => new[] { plan.Code, plan.Id }.Select(key => new { key, plan }))
            .GroupBy(item => item.key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().plan, StringComparer.OrdinalIgnoreCase);
        var enrolmentRows = await (
                from sub in db.Subscriptions.AsNoTracking()
                join user in db.Users.AsNoTracking() on sub.UserId equals user.Id into users
                from user in users.DefaultIfEmpty()
                where planCodes.Contains(sub.PlanId) || planIds.Contains(sub.PlanId)
                orderby sub.StartedAt descending
                select new { Subscription = sub, UserEmail = user == null ? null : user.Email })
            .Take(5000)
            .ToListAsync(ct);
        var enrolments = enrolmentRows
            .Select(row =>
            {
                planLookup.TryGetValue(row.Subscription.PlanId, out var plan);
                return new PortfolioExportEnrolment(
                    row.Subscription.Id,
                    row.Subscription.UserId,
                    row.UserEmail,
                    row.Subscription.PlanId,
                    plan?.Code,
                    plan?.Name,
                    row.Subscription.Status,
                    row.Subscription.StartedAt,
                    row.Subscription.ExpiresAt,
                    row.Subscription.WritingAssessmentsRemaining,
                    row.Subscription.SpeakingSessionsRemaining,
                    row.Subscription.AiCreditsRemaining,
                    row.Subscription.TutorBookUnlocked,
                    row.Subscription.BasicEnglishUnlocked);
            })
            .ToList();

        var addOnPurchases = await (
                from item in db.SubscriptionItems.AsNoTracking()
                join sub in db.Subscriptions.AsNoTracking() on item.SubscriptionId equals sub.Id
                join user in db.Users.AsNoTracking() on sub.UserId equals user.Id into users
                from user in users.DefaultIfEmpty()
                join addOn in db.BillingAddOns.AsNoTracking() on item.ItemCode equals addOn.Code into addOns
                from addOn in addOns.DefaultIfEmpty()
                where item.ItemType == "addon" || item.ItemType == "recurring_addon"
                orderby item.CreatedAt descending
                select new PortfolioExportAddOnPurchase(
                    item.Id,
                    item.SubscriptionId,
                    sub.UserId,
                    user == null ? null : user.Email,
                    item.ItemCode,
                    addOn == null ? null : addOn.Name,
                    item.Quantity,
                    item.QuoteId,
                    item.CheckoutSessionId,
                    item.StartsAt,
                    item.EndsAt))
            .Take(5000)
            .ToListAsync(ct);

        return TypedResults.Ok(new PortfolioExportResponse(
            DateTimeOffset.UtcNow,
            plans,
            enrolments,
            addOnPurchases));
    }

    private static IReadOnlyList<string> DeserializeStringArray(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            var list = new List<string>(doc.RootElement.GetArrayLength());
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.String)
                {
                    var value = element.GetString();
                    if (!string.IsNullOrWhiteSpace(value)) list.Add(value.Trim());
                }
            }
            return list;
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    // ── Catalog storefront presentation (admin CMS) ───────────────────────

    private static Task<string?> LoadCatalogPresentationJsonAsync(LearnerDbContext db, CancellationToken ct)
        => db.RuntimeSettings.AsNoTracking()
            .Where(r => r.Id == "default")
            .Select(r => r.CatalogPresentationJson)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The stored presentation document for the anonymous pricing response. Entries for codes that resolve only
    /// to rows the caller may not see (draft or hidden plans, inactive add-ons, a Tutor Book add-on withheld from
    /// this caller) are pruned so unreleased copy never leaks. Visible = the public plans plus every active
    /// add-on; everything else known is hidden. Null when nothing is left.
    /// </summary>
    private static async Task<JsonObject?> LoadPublicCatalogPresentationAsync(
        LearnerDbContext db,
        IEnumerable<string> publicPlanCodes,
        string? withheldAddOnCode,
        CancellationToken ct)
    {
        var root = CatalogPresentationDocument.Parse(await LoadCatalogPresentationJsonAsync(db, ct));
        if (root.Count == 0) return null;

        // Nothing keyed by code, nothing to prune: skip the two code queries.
        if (CatalogPresentationDocument.WebsitePackagesByCode(root) is null
            && root[CatalogPresentationDocument.ByCodeKey] is not JsonObject
            && root[CatalogPresentationDocument.PlacementsKey] is not JsonObject)
        {
            return root;
        }

        var visible = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in publicPlanCodes) visible.Add(CatalogPackageCodes.Normalize(code));

        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in await db.BillingPlans.AsNoTracking().Select(p => p.Code).ToListAsync(ct))
        {
            var normalized = CatalogPackageCodes.Normalize(code);
            if (!visible.Contains(normalized)) hidden.Add(normalized);
        }

        var withheld = CatalogPackageCodes.Normalize(withheldAddOnCode);
        foreach (var addOn in await db.BillingAddOns.AsNoTracking().Select(a => new { a.Code, a.Status }).ToListAsync(ct))
        {
            var normalized = CatalogPackageCodes.Normalize(addOn.Code);

            // Aliased codes are plan-only: a legacy add-on row sharing one is never the package.
            if (CatalogPackageCodes.Candidates(normalized).Count > 1) continue;

            if (addOn.Status == BillingAddOnStatus.Active && normalized != withheld) visible.Add(normalized);
            else hidden.Add(normalized);
        }

        hidden.ExceptWith(visible);
        CatalogPresentationDocument.PrunePublic(root, visible, hidden);
        return root.Count == 0 ? null : root;
    }

    private sealed record CatalogPresentationResponse(
        IReadOnlyList<string> PlanCodes,
        IReadOnlyList<string> AddOnCodes,
        JsonObject? Presentation,
        CatalogPresentationRevisions Revisions,
        IReadOnlyList<AdminCatalogPlanSummary> Plans,
        IReadOnlyList<AdminCatalogAddOnSummary> AddOns);

    private sealed record UpdateCatalogPresentationRequest(JsonElement? Presentation);

    private static string CatalogAdminId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string CatalogAdminName(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

    private static async Task<Ok<CatalogPresentationResponse>> AdminGetCatalogPresentation(
        HttpContext http,
        LearnerDbContext db,
        AdminService service,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";

        var planCodes = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft)
            .OrderBy(p => p.DisplayOrder).ThenBy(p => p.Code)
            .Select(p => p.Code)
            .ToListAsync(ct);

        var addOnCodes = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.Status == BillingAddOnStatus.Active
                && a.RequiresEligibleParent
                && (a.EligibilityFlag == "writing_addons"
                    || a.EligibilityFlag == "speaking_addons"
                    || a.EligibilityFlag == "tutor_book_discount"))
            .OrderBy(a => a.DisplayOrder).ThenBy(a => a.Code)
            .Select(a => a.Code)
            .ToListAsync(ct);

        // Revisions are hashed from the re-serialised subtrees (never the raw column text) so the
        // value matches what the save endpoints compute.
        var root = CatalogPresentationDocument.Parse(await LoadCatalogPresentationJsonAsync(db, ct));
        var plans = await service.ListCatalogPlanSummariesAsync(ct);
        var addOns = await service.ListCatalogAddOnSummariesAsync(ct);
        return TypedResults.Ok(new CatalogPresentationResponse(
            planCodes,
            addOnCodes,
            root.Count == 0 ? null : root,
            CatalogPresentationDocument.Revisions(root),
            plans,
            addOns));
    }

    /// <summary>Saves the Subscriptions &amp; Packages section (and any dirty linked billing rows) in one transaction.</summary>
    private static async Task<Ok<WebsitePackagesSaveResult>> AdminSaveWebsitePackages(
        SaveWebsitePackagesRequest request,
        HttpContext http,
        AdminService service,
        Oet2026CatalogSeeder seeder,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        var seed = await seeder.LoadSeedCopyAsync(ct);
        return TypedResults.Ok(await service.SaveWebsitePackagesAsync(
            CatalogAdminId(http), CatalogAdminName(http), request, seed, ct));
    }

    /// <summary>Saves the Catalog storefront section (storefront + per-card overlays); packages are untouched.</summary>
    private static async Task<Ok<StorefrontSaveResult>> AdminSaveStorefront(
        SaveStorefrontRequest request,
        HttpContext http,
        AdminService service,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        return TypedResults.Ok(await service.SaveStorefrontAsync(
            CatalogAdminId(http), CatalogAdminName(http), request, ct));
    }

    /// <summary>Saves where each package appears (sections + order). Display only: no billing row, price or access grant is touched.</summary>
    private static async Task<Ok<StorefrontSaveResult>> AdminSavePlacements(
        SavePlacementsRequest request,
        HttpContext http,
        AdminService service,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        return TypedResults.Ok(await service.SavePlacementsAsync(
            CatalogAdminId(http), CatalogAdminName(http), request, ct));
    }

}

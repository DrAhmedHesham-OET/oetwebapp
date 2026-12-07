using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.MockExams;

public sealed record MockExamSetImportRequest(JsonElement Manifest);
public sealed record MockExamSetTransitionRequest(string? Action);
public sealed record MockExamProductRequest(
    string? Code,
    string? Name,
    string? Description,
    decimal Price,
    string? Currency,
    int FullMocks,
    int WritingPersonal,
    int SpeakingMentor,
    int ValidityDays,
    List<string>? Professions,
    string? Status,
    int DisplayOrder,
    int? MaxQuantity,
    decimal? OriginalPriceGbp);

/// <summary>Admin content pipeline (brief section 12) and the Mock Exam products (sections 01 and 03).</summary>
public sealed partial class MockExamService
{
    private static object SetSummary(MockExamSet s) => new
    {
        id = s.Id,
        code = s.Code,
        version = s.Version,
        title = s.Title,
        status = s.Status,
        professions = s.ProfessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries),
        scoringMappingVersion = s.ScoringMappingVersion,
        calibrationReference = s.CalibrationReference,
        createdBy = s.CreatedBy,
        createdAt = s.CreatedAt,
        reviewedBy = s.ReviewedBy,
        approvedBy = s.ApprovedBy,
        approvedAt = s.ApprovedAt,
        publishedAt = s.PublishedAt,
        retiredAt = s.RetiredAt,
        validation = JsonSupport.Deserialize<JsonElement>(string.IsNullOrWhiteSpace(s.ValidationJson) ? "{}" : s.ValidationJson, default),
    };

    public async Task<object> AdminSetsAsync(CancellationToken ct)
    {
        var sets = await db.MockExamSets.AsNoTracking().OrderBy(s => s.Code).ThenByDescending(s => s.Version).ToListAsync(ct);
        var counts = await db.MockExamSittings.AsNoTracking().GroupBy(s => s.SetId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return new
        {
            sets = sets.Select(s => new { summary = SetSummary(s), sittings = counts.TryGetValue(s.Id, out var c) ? c : 0 }),
            inventory = await MockExamContentService.InventoryAsync(db, ct),
        };
    }

    public async Task<object> AdminSetAsync(string setId, CancellationToken ct)
    {
        var set = await db.MockExamSets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == setId, ct)
            ?? throw ApiException.NotFound("mock_exam_set_not_found", "Set not found.");
        return new
        {
            summary = SetSummary(set),
            manifest = JsonSupport.Deserialize<JsonElement>(set.ManifestJson, default),
            contentHash = set.ContentHash,
            mockBundleId = set.MockBundleId,
        };
    }

    public async Task<object> ImportSetAsync(string adminId, JsonElement manifest, CancellationToken ct)
    {
        var set = await MockExamContentService.ImportAsync(db, manifest.GetRawText(), adminId, ct);
        AuditContent(adminId, "Mock Exam Set Imported", set);
        await db.SaveChangesAsync(ct);
        return await AdminSetAsync(set.Id, ct);
    }

    public async Task<object> UpdateSetAsync(string adminId, string setId, JsonElement manifest, CancellationToken ct)
    {
        var set = await MockExamContentService.UpdateDraftAsync(db, setId, manifest.GetRawText(), ct);
        set.UpdatedAt = DateTimeOffset.UtcNow;
        AuditContent(adminId, "Mock Exam Set Draft Edited", set);
        await db.SaveChangesAsync(ct);
        return await AdminSetAsync(set.Id, ct);
    }

    public async Task<object> ValidateSetAsync(string setId, CancellationToken ct)
    {
        var set = await db.MockExamSets.FirstOrDefaultAsync(s => s.Id == setId, ct)
            ?? throw ApiException.NotFound("mock_exam_set_not_found", "Set not found.");
        var issues = await MockExamContentService.ValidateAsync(db, set, MockExamContentService.ManifestOf(set), ct);
        set.ValidationJson = MockExamContentService.SerializeValidation(issues, MockExamContentService.StoredFingerprint(set));
        await db.SaveChangesAsync(ct);
        return await AdminSetAsync(set.Id, ct);
    }

    public async Task<object> TransitionSetAsync(string adminId, string setId, string? action, CancellationToken ct)
    {
        var name = (action ?? string.Empty).Trim().ToLowerInvariant();
        if (name is not ("submit_review" or "return_draft" or "approve" or "publish" or "retire"))
            throw ApiException.Validation("mock_exam_set_action", "Unknown action.");
        var set = await MockExamContentService.TransitionAsync(db, setId, name, adminId, ct);
        await db.SaveChangesAsync(ct);
        return await AdminSetAsync(set.Id, ct);
    }

    private void AuditContent(string adminId, string action, MockExamSet set)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = DateTimeOffset.UtcNow, ActorId = adminId, ActorName = "admin",
            Action = action, ResourceType = "MockExamSet", ResourceId = set.Id,
            Details = MockExamLedger.Fit($"{set.Code} v{set.Version} ({set.Status})", 2000),
        });

    // ── Products ────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<object> AdminProductsAsync(CancellationToken ct)
    {
        var rows = await db.BillingAddOns.AsNoTracking().Where(a => a.AddonKind == MockExamCommerce.AddonKind)
            .OrderBy(a => a.DisplayOrder).ToListAsync(ct);
        var lotsByCode = await db.MockExamEntitlementLots.AsNoTracking().Where(l => l.ProductCode != null && l.Source == "order")
            .GroupBy(l => l.ProductCode!).Select(g => new { g.Key, Orders = g.Select(l => l.QuoteId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Orders, ct);
        return new
        {
            releaseMode = MockExamRelease.Mode,
            products = rows.Select(a =>
            {
                var terms = MockExamCommerce.ReadTerms(a.GrantEntitlementsJson);
                return new
                {
                    id = a.Id,
                    code = a.Code,
                    name = a.Name,
                    description = a.Description,
                    price = a.Price,
                    currency = a.Currency,
                    originalPriceGbp = a.OriginalPriceGbp,
                    status = a.Status.ToString(),
                    displayOrder = a.DisplayOrder,
                    maxQuantity = a.MaxQuantity,
                    fullMocks = terms.FullMocks,
                    writingPersonal = terms.WritingPersonal,
                    speakingMentor = terms.SpeakingMentor,
                    validityDays = terms.ValidityDays,
                    professions = terms.Professions,
                    orders = lotsByCode.TryGetValue(a.Code, out var n) ? n : 0,
                };
            }),
        };
    }

    /// <summary>Builds the add-on request. An active product needs an approved price and at least one unit.</summary>
    public static (AdminBillingAddOnCreateRequest Create, AdminBillingAddOnUpdateRequest Update) ProductRequests(MockExamProductRequest r)
    {
        var code = (r.Code ?? string.Empty).Trim().ToLowerInvariant();
        if (code.Length is < 3 or > 64 || !code.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
            throw ApiException.Validation("mock_exam_product_code", "Give a product code of 3-64 letters, digits, '_' or '-'.");
        if (string.IsNullOrWhiteSpace(r.Name)) throw ApiException.Validation("mock_exam_product_name", "Give the product a name.");
        var terms = new MockExamCommerce.Terms(
            Math.Clamp(r.FullMocks, 0, 50), Math.Clamp(r.WritingPersonal, 0, 50), Math.Clamp(r.SpeakingMentor, 0, 50),
            r.ValidityDays is > 0 and <= 1095 ? r.ValidityDays : TunableConfig.Tunables.MockExamsDefaultValidityDays.Value,
            (r.Professions ?? []).Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).Distinct().ToList());
        if (terms.TotalUnits == 0) throw ApiException.Validation("mock_exam_product_units", "A product must include at least one Full Mock or upgrade.");
        var status = string.IsNullOrWhiteSpace(r.Status) ? "draft" : r.Status.Trim().ToLowerInvariant();
        if (status is not ("draft" or "active" or "inactive" or "archived"))
            throw ApiException.Validation("mock_exam_product_status", "Choose draft, active, inactive or archived.");
        if (status == "active" && r.Price <= 0)
            throw ApiException.Validation("mock_exam_product_price", "An active product needs its approved price (owner decision).");
        var currency = string.IsNullOrWhiteSpace(r.Currency) ? "GBP" : r.Currency.Trim().ToUpperInvariant();
        var json = MockExamCommerce.WriteTermsJson(terms);
        var description = (r.Description ?? string.Empty).Trim();
        var create = new AdminBillingAddOnCreateRequest(
            code, r.Name.Trim(), description, r.Price, currency, "one_time", terms.ValidityDays, 0, r.DisplayOrder,
            IsRecurring: false, AppliesToAllPlans: true, IsStackable: true, QuantityStep: 1, MaxQuantity: r.MaxQuantity is > 0 ? r.MaxQuantity : 5,
            Status: status, CompatiblePlanCodesJson: "[]", GrantEntitlementsJson: json, OriginalPriceGbp: r.OriginalPriceGbp,
            AddonKind: MockExamCommerce.AddonKind, RequiresEligibleParent: false, LettersGranted: 0, SessionsGranted: 0);
        var update = new AdminBillingAddOnUpdateRequest(
            code, r.Name.Trim(), description, r.Price, currency, "one_time", terms.ValidityDays, 0, r.DisplayOrder,
            IsRecurring: false, AppliesToAllPlans: true, IsStackable: true, QuantityStep: 1, MaxQuantity: r.MaxQuantity is > 0 ? r.MaxQuantity : 5,
            Status: status, CompatiblePlanCodesJson: "[]", GrantEntitlementsJson: json, OriginalPriceGbp: r.OriginalPriceGbp,
            AddonKind: MockExamCommerce.AddonKind, RequiresEligibleParent: false, LettersGranted: 0, SessionsGranted: 0);
        return (create, update);
    }

    public async Task EnsureMockProductAsync(string addOnId, CancellationToken ct)
    {
        var ok = await db.BillingAddOns.AsNoTracking().AnyAsync(a => (a.Id == addOnId || a.Code == addOnId) && a.AddonKind == MockExamCommerce.AddonKind, ct);
        if (!ok) throw ApiException.NotFound("mock_exam_product_not_found", "Mock Exam product not found.");
    }
}

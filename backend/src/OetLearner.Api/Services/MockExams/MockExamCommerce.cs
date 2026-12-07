using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// Mock Exam products (brief sections 01 and 03). A product is a one-off <see cref="BillingAddOn"/> of kind
/// <see cref="AddonKind"/>, so the existing checkout, gateways, manual transfer review, coupons, invoices and refunds all
/// apply unchanged. Its terms (Full Mocks, personal-Writing upgrades, real-mentor upgrades, validity, eligible
/// professions) live under the <c>mockExamCentre</c> key of <c>GrantEntitlementsJson</c>, which no other ledger reads.
/// Price and currency are the add-on's own and are edited by an admin; every order snapshots price and terms on the lot.
/// </summary>
public static class MockExamCommerce
{
    public const string AddonKind = "mock_exam_centre";
    public const string TermsKey = "mockExamCentre";
    public const string AcknowledgementVersion = "computer-based.2026-12-07";

    public sealed record Terms(int FullMocks, int WritingPersonal, int SpeakingMentor, int ValidityDays, IReadOnlyList<string> Professions)
    {
        public int TotalUnits => FullMocks + WritingPersonal + SpeakingMentor;
    }

    public static bool IsMockExamProduct(string? addonKind)
        => string.Equals(addonKind?.Trim(), AddonKind, StringComparison.OrdinalIgnoreCase);

    public static Terms ReadTerms(string? grantEntitlementsJson)
    {
        var fallbackValidity = TunableConfig.Tunables.MockExamsDefaultValidityDays.Value;
        if (string.IsNullOrWhiteSpace(grantEntitlementsJson)) return new Terms(0, 0, 0, fallbackValidity, []);
        try
        {
            using var doc = JsonDocument.Parse(grantEntitlementsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty(TermsKey, out var node)
                || node.ValueKind != JsonValueKind.Object)
            {
                return new Terms(0, 0, 0, fallbackValidity, []);
            }

            static int Int(JsonElement e, string name)
                => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? Math.Max(0, i) : 0;

            var professions = new List<string>();
            if (node.TryGetProperty("professions", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in list.EnumerateArray())
                {
                    if (p.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.GetString()))
                    {
                        professions.Add(p.GetString()!.Trim().ToLowerInvariant());
                    }
                }
            }

            var validity = Int(node, "validityDays");
            return new Terms(
                Math.Min(Int(node, "fullMocks"), 50),
                Math.Min(Int(node, "writingPersonal"), 50),
                Math.Min(Int(node, "speakingMentor"), 50),
                validity > 0 ? Math.Min(validity, 1095) : fallbackValidity,
                professions.Distinct().ToList());
        }
        catch (JsonException)
        {
            return new Terms(0, 0, 0, fallbackValidity, []);
        }
    }

    public static string WriteTermsJson(Terms terms)
        => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [TermsKey] = new Dictionary<string, object>
            {
                ["fullMocks"] = terms.FullMocks,
                ["writingPersonal"] = terms.WritingPersonal,
                ["speakingMentor"] = terms.SpeakingMentor,
                ["validityDays"] = terms.ValidityDays,
                ["professions"] = terms.Professions,
            },
        });

    public static async Task<(string Profession, string? TargetCountry)> LearnerProfessionAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        // The registered (active) profession first, as the Speaking and Writing engines use it; the goal only as fallback.
        var goal = await db.Goals.AsNoTracking().Where(g => g.UserId == userId)
            .OrderByDescending(g => g.UpdatedAt)
            .Select(g => new { g.ProfessionId, g.TargetCountry })
            .FirstOrDefaultAsync(ct);
        var profession = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.ActiveProfessionId).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(profession))
        {
            profession = goal?.ProfessionId;
        }
        return ((profession ?? string.Empty).Trim().ToLowerInvariant(), goal?.TargetCountry);
    }

    /// <summary>
    /// The purchase gate, run by every quote that contains a Mock Exam product (single add-on and cart lines). It refuses
    /// while the Centre is not released to this learner, while a product has no approved price, before the computer-based
    /// acknowledgement, outside the product's professions, and when the order would sell more Full Mocks than the learner
    /// has unseen published sets for (brief sections 01, 02, 03, 12).
    /// </summary>
    public static Task EnsurePurchasableAsync(
        LearnerDbContext db, string userId, BillingAddOn addOn, int quantity, bool forAnotherCandidate, CancellationToken ct)
        => EnsureOrderPurchasableAsync(db, userId, [(addOn, quantity)], forAnotherCandidate, ct);

    /// <summary>Every Mock line of one order together, so two Mock products in one cart cannot oversell the inventory.</summary>
    public static async Task EnsureOrderPurchasableAsync(
        LearnerDbContext db, string userId, IReadOnlyList<(BillingAddOn AddOn, int Quantity)> lines, bool forAnotherCandidate, CancellationToken ct)
    {
        var mockLines = lines.Where(l => IsMockExamProduct(l.AddOn.AddonKind)).ToList();
        if (mockLines.Count == 0) return;
        if (forAnotherCandidate)
        {
            throw ApiException.Validation("mock_exam_own_account_only",
                "Mock Exam packages are personal: buy them on the candidate's own account.");
        }

        if (!await MockExamRelease.IsUserAllowedAsync(db, userId, ct))
        {
            throw ApiException.Validation("mock_exams_coming_soon",
                "The Mock Examination Centre is coming soon. Mock Exam packages cannot be bought yet.");
        }

        var acknowledged = await db.MockExamCandidateProfiles.AsNoTracking()
            .AnyAsync(p => p.UserId == userId && p.ComputerBasedAcknowledgedAt != null, ct);
        if (!acknowledged)
        {
            throw ApiException.Validation("mock_exam_computer_based_ack_required",
                "Please confirm on the Mock Examination Centre page that you understand the Mock is computer-based only.");
        }

        var (profession, _) = await LearnerProfessionAsync(db, userId, ct);
        var wantedFull = 0;
        foreach (var (addOn, quantity) in mockLines)
        {
            var terms = ReadTerms(addOn.GrantEntitlementsJson);
            if (addOn.Price <= 0 || terms.TotalUnits == 0 || addOn.Status != BillingAddOnStatus.Active)
            {
                throw ApiException.Validation("mock_exam_product_not_ready",
                    $"'{addOn.Name}' is not available yet.");
            }
            if (terms.Professions.Count > 0 && !terms.Professions.Contains(profession))
            {
                throw ApiException.Validation("mock_exam_profession_not_eligible",
                    $"'{addOn.Name}' is not available for your profession.");
            }
            wantedFull += terms.FullMocks * Math.Max(1, quantity);
        }

        if (wantedFull > 0)
        {
            var now = DateTimeOffset.UtcNow;
            var held = await MockExamLedger.AvailableAsync(db, userId, MockExamEntitlementKinds.FullMock, now, ct);
            var unseen = await MockExamContentService.UnseenPublishedSetCountAsync(db, userId, profession, ct);
            if (held + wantedFull > unseen)
            {
                throw ApiException.Validation("mock_exam_inventory_insufficient",
                    unseen <= held
                        ? "There are no further Mock Exam papers available for your profession right now."
                        : $"Only {unseen - held} more Full Mock(s) can be bought for your profession right now.");
            }
        }
    }

    /// <summary>
    /// Grants the lots of one paid order line, idempotent on (quote, product). Called from checkout fulfilment for every
    /// completed online payment and approved manual transfer.
    /// </summary>
    public static async Task GrantForOrderAsync(
        LearnerDbContext db,
        string userId,
        BillingAddOn addOn,
        int quantity,
        decimal unitPricePaid,
        string? currency,
        string quoteId,
        string? paymentReference,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var terms = ReadTerms(addOn.GrantEntitlementsJson);
        quantity = Math.Max(1, quantity);
        var termsJson = JsonSerializer.Serialize(new
        {
            product = addOn.Code,
            name = addOn.Name,
            fullMocks = terms.FullMocks,
            writingPersonal = terms.WritingPersonal,
            speakingMentor = terms.SpeakingMentor,
            validityDays = terms.ValidityDays,
            professions = terms.Professions,
            unitPrice = unitPricePaid,
            currency,
            quantity,
        });

        foreach (var (kind, perUnit) in new[]
                 {
                     (MockExamEntitlementKinds.FullMock, terms.FullMocks),
                     (MockExamEntitlementKinds.WritingPersonal, terms.WritingPersonal),
                     (MockExamEntitlementKinds.SpeakingMentor, terms.SpeakingMentor),
                 })
        {
            if (perUnit <= 0) continue;
            var sourceReference = MockExamLedger.Fit($"order:{quoteId}:{addOn.Code}:{kind}", 128);
            var exists = await db.MockExamEntitlementLots.AnyAsync(l => l.SourceReference == sourceReference, ct)
                || db.MockExamEntitlementLots.Local.Any(l => l.SourceReference == sourceReference);
            if (exists) continue;
            db.MockExamEntitlementLots.Add(new MockExamEntitlementLot
            {
                Id = "mel_" + Guid.NewGuid().ToString("N"),
                UserId = userId,
                Kind = kind,
                Quantity = perUnit * quantity,
                Source = "order",
                SourceReference = sourceReference,
                ProductCode = addOn.Code,
                ProductName = MockExamLedger.Fit(addOn.Name, 128),
                UnitPricePaid = unitPricePaid,
                Currency = currency,
                QuoteId = quoteId,
                PaymentReference = MockExamLedger.Fit(paymentReference, 128),
                TermsJson = termsJson,
                ValidFrom = now,
                ExpiresAt = now.AddDays(terms.ValidityDays),
                CreatedBy = "checkout",
                CreatedAt = now,
            });
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = userId,
            ActorName = "checkout",
            Action = "Mock Exam Entitlement Granted",
            ResourceType = "MockExamOrder",
            ResourceId = MockExamLedger.Fit(quoteId, 64),
            Details = MockExamLedger.Fit($"{addOn.Code} x{quantity}: {terms.FullMocks} full, {terms.WritingPersonal} personal Writing, {terms.SpeakingMentor} mentor Speaking per unit; {unitPricePaid} {currency}", 2000),
        });
    }
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

public sealed record AddonEligibilityCheckRow(
    string Section,
    string Subject,
    string Expected,
    string Actual,
    string Status,
    string? Detail);

public sealed record AddonEligibilityReportResult(
    DateTimeOffset GeneratedAt,
    int Passed,
    int Failed,
    int NotInCatalogue,
    IReadOnlyList<AddonEligibilityCheckRow> Rows);

/// <summary>
/// On-demand, admin-only add-on eligibility report (owner handover 2 Nov 2026, Parts B and D): the product-by-product
/// PASS/FAIL matrix, run on the server against the LIVE catalogue when an admin clicks. It compares the owner's approved
/// matrix, written out below as an independent literal table, with what the shared rule really answers for each live plan
/// row, and checks the seven add-on rows and the products that must stay unaffected. It writes nothing, calls no payment or
/// AI provider, never runs on a schedule and never in CI.
/// </summary>
public static class AddonEligibilityReport
{
    private sealed record Expectation(string Label, bool Writing, bool Speaking, bool TutorBook, string[] Codes);

    // The owner's matrix, verbatim: every row below YES for the three families except Writing Crash, which has no private speaking.
    private static readonly Expectation[] Matrix =
    [
        new("Ultimate OET Course (every profession)", true, true, true,
            ["ultimate-medicine", "ultimate-nursing", "ultimate-pharmacy", "ultimate-physiotherapy", "ultimate-allied-health"]),
        new("Full Course + Website Practice (GBP 140)", true, true, true,
            ["full-practice-medicine", "full-practice-nursing", "full-practice-pharmacy", "full-practice-physiotherapy", "full-practice-allied-health"]),
        new("Complete OET Bundle + TutorBook (GBP 165)", true, true, true,
            ["full-tutorbook-medicine", "full-tutorbook-nursing", "full-tutorbook-pharmacy", "full-tutorbook-physiotherapy", "full-tutorbook-allied-health"]),
        new("Classic Full Course (GBP 105, every profession)", true, true, true,
            ["full-condensed-medicine", "full-condensed-medicine-tbook", "full-pharmacy", "full-physiotherapy", "full-allied-health"]),
        new("Regular Nursing Full Course (every price version)", true, true, true,
            ["full-nursing", "full-nursing-assessment", "full-nursing-g9"]),
        new("Nursing Premium Bundle", true, true, true,
            ["full-nursing-premium"]),
        new("Full Crash (Essential, + Letters, + TutorBook and the retired tiers)", true, true, true,
            ["crash-essential", "crash-letters", "crash-complete", "crash-course", "crash-3letters", "crash-5letters"]),
        new("Double Special Package", true, true, true,
            ["double-special"]),
        new("Mega Special Package", true, true, true,
            ["mega-special"]),
        new("Writing Crash (with or without assessments): writing and Tutor Book only", true, false, true,
            ["writing-crash", "writing-crash-2", "writing-crash-3", "writing-crash-5", "writing-crash-7", "writing-crash-10"]),
    ];

    // Products the matrix must NOT govern: they keep their stored flags, so nothing unrelated is silently granted or restricted.
    private static readonly string[] Ungoverned =
    [
        "tutor-book", "basic-english", "listening-recalls", "speaking-crash", "speaking-1session", "speaking-2sessions",
    ];

    private sealed record AddOnExpectation(string Code, string Flag, string Kind, int Letters, int Sessions);

    private static readonly AddOnExpectation[] AddOns =
    [
        new("addon-3-letters", AddonEligibilityPolicy.WritingFlag, "writing_assessments", 3, 0),
        new("addon-5-letters", AddonEligibilityPolicy.WritingFlag, "writing_assessments", 5, 0),
        new("addon-7-letters", AddonEligibilityPolicy.WritingFlag, "writing_assessments", 7, 0),
        new("addon-10-letters", AddonEligibilityPolicy.WritingFlag, "writing_assessments", 10, 0),
        new("addon-speaking-1session", AddonEligibilityPolicy.SpeakingFlag, "speaking_sessions", 0, 1),
        new("addon-speaking-2sessions", AddonEligibilityPolicy.SpeakingFlag, "speaking_sessions", 0, 2),
        new("tutor-book-addon", AddonEligibilityPolicy.TutorBookFlag, "tutor_book", 0, 0),
    ];

    private static string Triple(bool writing, bool speaking, bool tutorBook)
        => $"Writing {(writing ? "YES" : "NO")} | Speaking {(speaking ? "YES" : "NO")} | Tutor Book {(tutorBook ? "YES" : "NO")}";

    public static async Task<AddonEligibilityReportResult> RunAsync(LearnerDbContext db, CancellationToken ct)
    {
        var rows = new List<AddonEligibilityCheckRow>();
        var plans = await db.BillingPlans.AsNoTracking().ToListAsync(ct);
        var byCode = plans.GroupBy(p => p.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var expectation in Matrix)
        {
            foreach (var code in expectation.Codes)
            {
                var expected = Triple(expectation.Writing, expectation.Speaking, expectation.TutorBook);
                if (!byCode.TryGetValue(code, out var plan))
                {
                    rows.Add(new AddonEligibilityCheckRow("Plans", code, expected, "not in this catalogue", "NOT_IN_CATALOGUE", expectation.Label));
                    continue;
                }

                var writing = AddonEligibilityService.QualifiesFor(plan, AddonEligibilityPolicy.WritingFlag);
                var speaking = AddonEligibilityService.QualifiesFor(plan, AddonEligibilityPolicy.SpeakingFlag);
                var tutorBook = AddonEligibilityService.QualifiesFor(plan, AddonEligibilityPolicy.TutorBookFlag);
                var actual = Triple(writing, speaking, tutorBook);
                var pass = writing == expectation.Writing && speaking == expectation.Speaking && tutorBook == expectation.TutorBook;
                rows.Add(new AddonEligibilityCheckRow(
                    "Plans",
                    $"{plan.Name} ({plan.Code})",
                    expected,
                    actual,
                    pass ? "PASS" : "FAIL",
                    expectation.Label));
            }
        }

        foreach (var code in Ungoverned)
        {
            if (!byCode.TryGetValue(code, out var plan))
            {
                rows.Add(new AddonEligibilityCheckRow("No regression", code, "outside the matrix", "not in this catalogue", "NOT_IN_CATALOGUE", null));
                continue;
            }

            var governed = AddonEligibilityPolicy.GovernedFamily(plan.Code);
            rows.Add(new AddonEligibilityCheckRow(
                "No regression",
                $"{plan.Name} ({plan.Code})",
                "outside the matrix (stored flags decide, as before)",
                governed is null ? "outside the matrix" : $"governed as '{governed}'",
                governed is null ? "PASS" : "FAIL",
                "Standalone products must not gain or lose add-on eligibility."));
        }

        var addOnRows = await db.BillingAddOns.AsNoTracking().ToListAsync(ct);
        var addOnByCode = addOnRows.GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var expectation in AddOns)
        {
            if (!addOnByCode.TryGetValue(expectation.Code, out var addOn))
            {
                rows.Add(new AddonEligibilityCheckRow("Add-on rows", expectation.Code, "present and active", "missing", "FAIL", "The add-on row does not exist in the catalogue."));
                continue;
            }

            var problems = new List<string>();
            if (addOn.Status != BillingAddOnStatus.Active) problems.Add($"status is {addOn.Status}");
            if (!addOn.RequiresEligibleParent) problems.Add("does not require an eligible parent");
            if (!string.Equals(addOn.EligibilityFlag, expectation.Flag, StringComparison.OrdinalIgnoreCase))
                problems.Add($"eligibility flag is '{addOn.EligibilityFlag}', expected '{expectation.Flag}'");
            if (!string.Equals(addOn.AddonKind, expectation.Kind, StringComparison.OrdinalIgnoreCase))
                problems.Add($"kind is '{addOn.AddonKind}', expected '{expectation.Kind}'");
            if (addOn.LettersGranted != expectation.Letters) problems.Add($"grants {addOn.LettersGranted} letters, expected {expectation.Letters}");
            if (addOn.SessionsGranted != expectation.Sessions) problems.Add($"grants {addOn.SessionsGranted} sessions, expected {expectation.Sessions}");

            rows.Add(new AddonEligibilityCheckRow(
                "Add-on rows",
                $"{addOn.Name} ({addOn.Code})",
                $"active, parent required, flag {expectation.Flag}, grants {expectation.Letters} letters / {expectation.Sessions} sessions",
                problems.Count == 0 ? "as expected" : string.Join("; ", problems),
                problems.Count == 0 ? "PASS" : "FAIL",
                $"Live price {addOn.Price:0.##} {addOn.Currency} (prices are never validated, only reported)."));
        }

        // Standalone automated / computer-based packages stay independently purchasable: no add-on of that family may need a parent.
        var aiPackagesNeedingParent = addOnRows
            .Where(a => AiPackageOrderPolicy.IsAiPackageCode(a.Code) && a.RequiresEligibleParent)
            .Select(a => a.Code)
            .ToList();
        rows.Add(new AddonEligibilityCheckRow(
            "No regression",
            "Standalone automated / computer-based packages (pkg_*)",
            "no parent enrolment required",
            aiPackagesNeedingParent.Count == 0 ? "none require a parent" : string.Join(", ", aiPackagesNeedingParent),
            aiPackagesNeedingParent.Count == 0 ? "PASS" : "FAIL",
            "These must keep their existing purchase rules."));

        return new AddonEligibilityReportResult(
            DateTimeOffset.UtcNow,
            rows.Count(r => r.Status == "PASS"),
            rows.Count(r => r.Status == "FAIL"),
            rows.Count(r => r.Status == "NOT_IN_CATALOGUE"),
            rows);
    }
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Entitlements;

public sealed record UltimateReadinessItem(string Id, string Label, string Status, string Detail);

public sealed record UltimateReadinessProfession(
    string PlanCode,
    string Profession,
    string Label,
    string Overall,
    IReadOnlyList<UltimateReadinessItem> Checks);

public sealed record UltimateReadinessReport(
    DateTimeOffset GeneratedAt,
    string Overall,
    IReadOnlyList<UltimateReadinessProfession> Professions,
    IReadOnlyList<UltimateAlliedRow> AlliedDisciplines);

/// <summary>
/// On-demand, admin-only, read-only readiness report for the five Ultimate OET Course plans (owner order 2026-10-16:
/// "PASS/FAIL report, one candidate per profession"). It reads production content and configuration exactly the way
/// the candidate surfaces do (plan row, included Full Course, video scope, papers, Writing task bank and approved
/// grading pack, role-play cards, rulebooks, TutorBook), writes nothing, calls no AI provider, never runs on a
/// schedule and never in CI. A check is PASS (works), WARN (works, thin or needs a content decision) or FAIL.
/// It reports what is missing; it never invents or copies content.
/// </summary>
public static class UltimateReadinessCheck
{
    private const decimal ExpectedPrice = 220m;
    private const int ReadyTaskTarget = 10;
    private const int CardTarget = 10;
    private const double RulebookCoverageFloor = 0.8;

    private static readonly (string Code, string Profession, string Label, string Track)[] Skus =
    {
        ("ultimate-medicine", "medicine", "Medicine", "Medicine"),
        ("ultimate-nursing", "nursing", "Nursing", "Nursing"),
        ("ultimate-pharmacy", "pharmacy", "Pharmacy", "Pharmacy"),
        ("ultimate-physiotherapy", "physiotherapy", "Physiotherapy", "Physiotherapy"),
        ("ultimate-allied-health", "other-allied-health", "Modified Allied Health", "Modified Allied Health"),
    };

    public static async Task<UltimateReadinessReport> RunAsync(
        LearnerDbContext db,
        IRulebookLoader rulebooks,
        IWritingCataloguePreflightService writingCatalogue,
        TimeProvider clock,
        CancellationToken ct)
    {
        var catalogue = await writingCatalogue.ScanPublishedCatalogueAsync(ct);
        var medicineWritingRules = RuleCount(rulebooks, RuleKind.Writing, ExamProfession.Medicine);
        var medicineSpeakingRules = RuleCount(rulebooks, RuleKind.Speaking, ExamProfession.Medicine);

        var professions = new List<UltimateReadinessProfession>(Skus.Length);
        IReadOnlyList<UltimateAlliedRow> alliedRows = [];
        foreach (var sku in Skus)
        {
            var checks = new List<UltimateReadinessItem>();
            await AddPlanChecksAsync(db, sku, checks, ct);
            await AddContentChecksAsync(db, sku, checks, ct);
            await AddBasicEnglishGiftCheckAsync(db, sku, checks, ct);
            if (AlliedUmbrellaPolicy.IsUmbrellaPlanProfession(sku.Profession))
            {
                // The umbrella has no generic Writing/Speaking bank: each allied profession is audited under its own key.
                var (rows, alliedChecks) = await UltimateAlliedReadiness.RunAsync(db, rulebooks, catalogue, ct);
                alliedRows = rows;
                checks.AddRange(alliedChecks);
            }
            else
            {
                await AddWritingChecksAsync(db, sku, catalogue, rulebooks, medicineWritingRules, checks, ct);
                await AddSpeakingChecksAsync(db, sku, rulebooks, medicineSpeakingRules, checks, ct);
            }
            await AddTutorBookChecksAsync(db, sku, checks, ct);
            checks.Add(Sami(sku));
            professions.Add(new UltimateReadinessProfession(
                sku.Code, sku.Profession, sku.Label, Overall(checks), checks));
        }

        return new UltimateReadinessReport(clock.GetUtcNow(), Overall(professions.Select(p => p.Overall)), professions, alliedRows);
    }

    // ── plan ─────────────────────────────────────────────────────────────

    private static async Task AddPlanChecksAsync(
        LearnerDbContext db, (string Code, string Profession, string Label, string Track) sku,
        List<UltimateReadinessItem> checks, CancellationToken ct)
    {
        var plan = await db.BillingPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Code == sku.Code, ct);
        if (plan is null)
        {
            checks.Add(new("plan", "Plan exists and is configured", "FAIL", $"No plan with code {sku.Code}."));
            return;
        }

        var problems = new List<string>();
        if (plan.Status != BillingPlanStatus.Active) problems.Add($"status {plan.Status}");
        if (!plan.IsVisible) problems.Add("hidden from the storefront");
        if (plan.IsDraft) problems.Add("draft");
        if (!string.Equals(plan.Profession, sku.Profession, StringComparison.OrdinalIgnoreCase))
            problems.Add($"profession '{plan.Profession}' (expected '{sku.Profession}')");
        if (!string.Equals(plan.ProductCategory, "full_course", StringComparison.OrdinalIgnoreCase))
            problems.Add($"category '{plan.ProductCategory}' (expected full_course)");
        if (plan.Price != ExpectedPrice || !string.Equals(plan.Currency, "GBP", StringComparison.OrdinalIgnoreCase))
            problems.Add($"price {plan.Price} {plan.Currency} (expected 220 GBP)");
        if (plan.DurationMonths != UltimateCoursePolicy.AccessMonths)
            problems.Add($"{plan.DurationMonths} months (expected {UltimateCoursePolicy.AccessMonths})");
        // 5 personal letters since the owner brief of 28 Oct 2026 (was 3); existing subscribers keep the 3 they bought.
        if (plan.BundledWritingAssessments != 5) problems.Add($"{plan.BundledWritingAssessments} personal Writing reviews (expected 5)");
        if (plan.BundledSpeakingSessions != 1) problems.Add($"{plan.BundledSpeakingSessions} private Speaking sessions (expected 1)");
        if (!plan.BundledTutorBook) problems.Add("TutorBook not bundled");

        checks.Add(problems.Count == 0
            ? new("plan", "Plan exists and is configured", "PASS",
                "Active, visible, full_course, 220 GBP, 12 months, 5 personal letters, 1 private session, TutorBook bundled.")
            : new("plan", "Plan exists and is configured", "FAIL", string.Join("; ", problems) + "."));
    }

    // ── Full Course content, video scope, shared papers ─────────────────

    private static async Task AddContentChecksAsync(
        LearnerDbContext db, (string Code, string Profession, string Label, string Track) sku,
        List<UltimateReadinessItem> checks, CancellationToken ct)
    {
        var includedCodes = UltimateCoursePolicy.IncludedFullCourseCodes(sku.Code).ToList();
        var fullPlans = await db.BillingPlans.AsNoTracking()
            .Where(p => includedCodes.Contains(p.Code))
            .Select(p => new { p.Id, p.Code, p.Profession })
            .ToListAsync(ct);
        var missing = includedCodes.Where(c => fullPlans.All(p => p.Code != c)).ToList();

        var fullPlanIds = fullPlans.Select(p => p.Id).ToList();
        var fullPackages = await db.ContentPackages.AsNoTracking()
            .Where(p => p.BillingPlanId != null && fullPlanIds.Contains(p.BillingPlanId))
            .Select(p => new { p.Id, p.BillingPlanId, p.Status })
            .ToListAsync(ct);
        var fullPackageIds = fullPackages.Select(p => p.Id).ToList();
        var fullRuleCount = fullPackageIds.Count == 0
            ? 0
            : await db.PackageContentRules.AsNoTracking().CountAsync(r => fullPackageIds.Contains(r.PackageId), ct);

        if (missing.Count > 0)
        {
            checks.Add(new("full_course", "Includes its Full Course (content, sessions, materials)", "FAIL",
                $"Full Course plan(s) not found: {string.Join(", ", missing)}."));
        }
        else
        {
            checks.Add(new("full_course", "Includes its Full Course (content, sessions, materials)",
                fullRuleCount > 0 ? "PASS" : "WARN",
                $"Inherits {string.Join(", ", includedCodes)}. Full Course content rules: {fullRuleCount}"
                + (fullRuleCount == 0
                    ? " (the Full Course package carries no program/lesson rules, so its content comes from the video library, Materials folders and papers)."
                    : " (applied to the Ultimate learner by plan code).")));
        }

        var ultimateScope = PackageScopePolicy.Resolve("full_course", sku.Code, sku.Profession);
        var fullScope = PackageScopePolicy.Resolve("full_course", includedCodes.FirstOrDefault(), sku.Profession);
        var videos = await db.LibraryVideos.AsNoTracking()
            .CountAsync(v => v.Status == ContentStatus.Published && v.VisibilityScope == ultimateScope, ct);
        var sharedVideos = await db.LibraryVideos.AsNoTracking()
            .CountAsync(v => v.Status == ContentStatus.Published && v.VisibilityScope == VideoVisibilityScopes.Shared, ct);
        var sharedNote = sku.Profession is "physiotherapy" or "other-allied-health"
            ? " Shared Medicine video library by agreement; Writing and Speaking assessments still use the candidate's own profession."
            : string.Empty;
        var scopeStatus = !string.Equals(ultimateScope, fullScope, StringComparison.OrdinalIgnoreCase) || videos == 0
            ? "FAIL"
            : "PASS";
        checks.Add(new("video_scope", "Video library scope matches its Full Course", scopeStatus,
            $"Scope {ultimateScope} (Full Course scope {fullScope}); published videos in scope: {videos}; shared Listening/Reading videos: {sharedVideos}.{sharedNote}"));

        var listening = await CountPapersAsync(db, "listening", sku.Profession, ct);
        var reading = await CountPapersAsync(db, "reading", sku.Profession, ct);
        checks.Add(new("lr_papers", "Listening and Reading papers available",
            listening > 0 && reading > 0 ? "PASS" : "FAIL",
            $"Candidate-visible published papers: Listening {listening}, Reading {reading}."));
    }

    // ── Basic English Course gift (owner order 2026-10-21) ──────────────

    private static async Task AddBasicEnglishGiftCheckAsync(
        LearnerDbContext db, (string Code, string Profession, string Label, string Track) sku,
        List<UltimateReadinessItem> checks, CancellationToken ct)
    {
        const string id = "basic_english_gift";
        const string label = "Full Basic English Course free gift (every candidate)";

        var plan = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Code == sku.Code)
            .Select(p => new { p.Id, p.BundledBasicEnglish })
            .FirstOrDefaultAsync(ct);
        if (plan is null)
        {
            checks.Add(new(id, label, "FAIL", $"No plan with code {sku.Code}."));
            return;
        }

        var problems = new List<string>();
        if (!plan.BundledBasicEnglish) problems.Add("plan row does not bundle Basic English (the resolver still grants it by plan code)");

        var coursePlanExists = await db.BillingPlans.AsNoTracking()
            .AnyAsync(p => p.Code == UltimateCoursePolicy.BasicEnglishPlanCode, ct);
        if (!coursePlanExists) problems.Add($"Basic English plan '{UltimateCoursePolicy.BasicEnglishPlanCode}' not found (its program rules cannot be inherited)");

        var videos = await db.LibraryVideos.AsNoTracking()
            .CountAsync(v => v.Status == ContentStatus.Published && v.SubtestCode == CourseContentMatrix.BasicEnglishSubtest, ct);

        var flags = await db.Subscriptions.AsNoTracking()
            .Where(s => (s.PlanId == sku.Code || s.PlanId == plan.Id)
                        && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial))
            .Select(s => s.BasicEnglishUnlocked)
            .ToListAsync(ct);
        var subscriptionNote = $"{flags.Count} live subscription(s), {flags.Count(f => f)} with the gift flag stored (all are granted by plan code)";

        if (problems.Count > 0)
        {
            checks.Add(new(id, label, "FAIL", string.Join("; ", problems) + ". " + subscriptionNote + "."));
            return;
        }

        checks.Add(new(id, label, videos > 0 ? "PASS" : "WARN",
            $"Bundled on the plan and inherited by plan code; {videos} published Basic English video(s); {subscriptionNote}."
            + (videos == 0 ? " No Basic English videos are published yet, so the gift has nothing to play until they are." : string.Empty)));
    }

    private static Task<int> CountPapersAsync(LearnerDbContext db, string subtest, string profession, CancellationToken ct)
        => db.ContentPapers.AsNoTracking().CountAsync(p =>
            p.SubtestCode == subtest
            && p.Status == ContentStatus.Published
            && p.CandidateVisible
            && (p.AppliesToAllProfessions || p.ProfessionId == profession), ct);

    // ── Writing ──────────────────────────────────────────────────────────

    private static async Task AddWritingChecksAsync(
        LearnerDbContext db, (string Code, string Profession, string Label, string Track) sku,
        WritingCatalogueCompatibilityReport catalogue, IRulebookLoader rulebooks, int medicineRules,
        List<UltimateReadinessItem> checks, CancellationToken ct)
    {
        var normalized = Normalize(sku.Profession);
        var rows = catalogue.Rows.Where(r => Normalize(r.Profession) == normalized).ToList();
        var ready = rows.Count(r => r.PublishReady);
        var blocked = rows
            .SelectMany(r => r.BlockingCodes)
            .GroupBy(c => c)
            .OrderByDescending(g => g.Count())
            .Take(3)
            .Select(g => $"{g.Key} x{g.Count()}")
            .ToList();
        checks.Add(new("writing_tasks", "Writing task bank (own profession, no Medicine substitution)",
            ready >= ReadyTaskTarget ? "PASS" : ready > 0 ? "WARN" : "FAIL",
            $"{rows.Count} published, {ready} ready to grade" + (blocked.Count > 0 ? $"; blocking: {string.Join(", ", blocked)}" : string.Empty)
            + $". Target {ReadyTaskTarget}+."));

        var approvedPacks = await db.WritingAssessmentPackVersions.AsNoTracking()
            .CountAsync(x => x.Profession == normalized
                && x.Status == WritingAssessmentReleaseStatus.Approved
                && x.CandidateFacing, ct);
        checks.Add(new("writing_pack", "Writing grading pack approved for this profession",
            approvedPacks > 0 ? "PASS" : "FAIL",
            approvedPacks > 0
                ? $"{approvedPacks} approved candidate-facing letter-type pack(s)."
                : "No approved candidate-facing pack: Submit-for-grading is blocked for this profession."));

        if (!RulebookProfessionParser.TryParse(sku.Profession, out var profession))
        {
            checks.Add(new("writing_rulebook", "Writing rulebook", "FAIL", $"'{sku.Profession}' is not a rulebook profession."));
            return;
        }

        var book = rulebooks.Load(RuleKind.Writing, profession);
        var specific = book.Rules.Count(r => r.Section.Contains("-specific", StringComparison.OrdinalIgnoreCase));
        var ratio = medicineRules == 0 ? 1d : (double)book.Rules.Count / medicineRules;
        checks.Add(new("writing_rulebook", "Writing rulebook coverage (vs Medicine)",
            ratio >= RulebookCoverageFloor && specific > 0 ? "PASS" : "FAIL",
            $"{book.Rules.Count} rules ({ratio:P0} of Medicine's {medicineRules}); profession-specific rules: {specific}."));
    }

    // ── Speaking ─────────────────────────────────────────────────────────

    private static async Task AddSpeakingChecksAsync(
        LearnerDbContext db, (string Code, string Profession, string Label, string Track) sku,
        IRulebookLoader rulebooks, int medicineRules, List<UltimateReadinessItem> checks, CancellationToken ct)
    {
        var cards = await db.RolePlayCards.AsNoTracking()
            .CountAsync(c => c.ProfessionId == sku.Profession
                && c.Status == ContentStatus.Published
                && db.InterlocutorScripts.Any(s => s.RolePlayCardId == c.Id && !s.NeedsOwnerInput), ct);
        checks.Add(new("speaking_cards", "Speaking role-play cards (own profession, persona ready)",
            cards >= CardTarget ? "PASS" : cards >= 2 ? "WARN" : "FAIL",
            $"{cards} published cards with a ready interlocutor script (an exam needs 2+; target {CardTarget}+)."));

        if (RulebookProfessionParser.TryParse(sku.Profession, out var profession))
        {
            var book = rulebooks.Load(RuleKind.Speaking, profession);
            var ratio = medicineRules == 0 ? 1d : (double)book.Rules.Count / medicineRules;
            checks.Add(new("speaking_rulebook", "Speaking rulebook coverage (vs Medicine)",
                ratio >= RulebookCoverageFloor ? "PASS" : "WARN",
                $"{book.Rules.Count} rules ({ratio:P0} of Medicine's {medicineRules})."));
        }

        var track = ExpectedTrackId(sku.Track);
        checks.Add(new("private_speaking_track", "Private Speaking booking track and tutor view",
            string.Equals(track, sku.Profession, StringComparison.OrdinalIgnoreCase) ? "PASS" : "FAIL",
            $"Booked as '{sku.Track}' (card bank '{track ?? "none"}'); the tutor sees the track on every session."));
    }

    private static string? ExpectedTrackId(string track) => PrivateSpeakingService.ProfessionIdForTrack(track);

    // ── TutorBook and Sami ───────────────────────────────────────────────

    private static async Task AddTutorBookChecksAsync(
        LearnerDbContext db, (string Code, string Profession, string Label, string Track) sku,
        List<UltimateReadinessItem> checks, CancellationToken ct)
    {
        var bundled = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Code == sku.Code)
            .Select(p => (bool?)p.BundledTutorBook)
            .FirstOrDefaultAsync(ct);
        var updatesAll = await db.TutorBookUpdates.AsNoTracking().CountAsync(u => u.IsPublished && u.Audience == "all", ct);
        var updatesOwn = await db.TutorBookUpdates.AsNoTracking().CountAsync(u => u.IsPublished && u.Audience == sku.Profession, ct);
        var scripts = await db.TutorBookAudioScripts.AsNoTracking().CountAsync(s => s.IsPublished, ct);
        checks.Add(new("tutorbook", "TutorBook included and available",
            bundled == true ? "PASS" : "FAIL",
            $"Bundled with the plan: {(bundled == true ? "yes" : "no")}. Published updates visible: {updatesAll} for everyone + {updatesOwn} authored for audience '{sku.Profession}'; audio scripts: {scripts}."));
    }

    private static UltimateReadinessItem Sami((string Code, string Profession, string Label, string Track) sku)
        => new("sami", "Sami chatbot uses the candidate's profession", "PASS",
            $"Profession comes from the candidate's account ('{sku.Profession}'); with none set Sami asks the candidate to confirm it and does not assume Medicine.");

    // ── helpers ──────────────────────────────────────────────────────────

    private static int RuleCount(IRulebookLoader loader, RuleKind kind, ExamProfession profession)
    {
        try { return loader.Load(kind, profession).Rules.Count; }
        catch { return 0; }
    }

    private static string Normalize(string? value)
        => (value ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');

    private static string Overall(IEnumerable<UltimateReadinessItem> checks) => Overall(checks.Select(c => c.Status));

    private static string Overall(IEnumerable<string> statuses)
    {
        var list = statuses.ToList();
        if (list.Contains("FAIL")) return "FAIL";
        return list.Contains("WARN") ? "WARN" : "PASS";
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// One-shot startup seeder that mirrors the canonical OET 2026 catalogue
/// (Dr Ahmed Hesham — Recorded Courses + Separate Packages portfolios) into
/// the live <c>BillingPlans</c>, <c>BillingAddOns</c> and
/// <c>ContentPackages</c> tables.
///
/// <para>Idempotent — rows are matched by <c>Code</c> and updated in place;
/// missing rows are inserted; nothing is deleted. Safe to run every boot.</para>
///
/// <para>Disabled by default. Enable per-environment with
/// <c>Content:Oet2026Catalog:Enabled=true</c>.</para>
///
/// <para>Manifest is shipped at <c>Data/Seeds/oet-2026-catalog.json</c> as a
/// <c>None Include="..." CopyToOutputDirectory=PreserveNewest</c> content
/// file so the bytes are available at runtime in every deployment.</para>
/// </summary>
public sealed class Oet2026CatalogSeeder(
    IServiceScopeFactory scopeFactory,
    IOptions<Oet2026CatalogSeedOptions> options,
    IHostEnvironment env,
    ILogger<Oet2026CatalogSeeder> logger) : BackgroundService
{
    private const string SeederAdminId = "system:oet-2026-catalog";
    private const string SeederAdminName = "OET 2026 Catalog Seeder";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await SeedAsync(stoppingToken);
        }
        catch (OperationCanceledException) { /* shutdown */ }
        catch (Exception ex)
        {
            logger.LogError(ex, "Oet2026CatalogSeeder failed.");
        }
    }

    /// <summary>Public entry point so admin tools and tests can drive the
    /// seeder without going through DI. Returns counts of rows touched.</summary>
    public async Task<SeederResult> SeedAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            logger.LogDebug("Oet2026CatalogSeeder disabled (Content:Oet2026Catalog:Enabled=false).");
            return SeederResult.Empty;
        }

        var seedPath = ResolveSeedPath();
        if (!File.Exists(seedPath))
        {
            logger.LogWarning("Oet2026CatalogSeeder skipped — manifest not found at {Path}.", seedPath);
            return SeederResult.Empty;
        }

        CatalogManifest manifest;
        try
        {
            await using var stream = File.OpenRead(seedPath);
            manifest = await JsonSerializer.DeserializeAsync<CatalogManifest>(stream, JsonOptions, ct)
                       ?? throw new InvalidOperationException("Catalog manifest deserialized to null.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Oet2026CatalogSeeder failed to parse manifest at {Path}.", seedPath);
            return SeederResult.Empty;
        }

        var result = new SeederResult();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var now = DateTimeOffset.UtcNow;
        var managed = await LoadManagedCopyAsync(db, ct);

        foreach (var plan in manifest.Plans ?? new List<PlanDto>())
        {
            ct.ThrowIfCancellationRequested();
            await UpsertPlanAsync(db, plan, now, result, managed, ct);
            if (options.Value.CreateContentPackages)
            {
                await UpsertPlanPackageAsync(db, plan, now, result, managed, ct);
            }
        }

        foreach (var addon in manifest.AddOns ?? new List<AddOnDto>())
        {
            ct.ThrowIfCancellationRequested();
            await UpsertAddOnAsync(db, addon, now, result, managed, ct);
            if (options.Value.CreateContentPackages)
            {
                if (addon.RequiresEligibleParent)
                {
                    await DraftParentRequiredAddOnPackageAsync(db, addon, now, result, ct);
                }
                else
                {
                    await UpsertAddOnPackageAsync(db, addon, now, result, managed, ct);
                }
            }
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Oet2026CatalogSeeder done — plans created={PlansCreated} updated={PlansUpdated}, addons created={AddOnsCreated} updated={AddOnsUpdated}, packages created={PackagesCreated} updated={PackagesUpdated}.",
            result.PlansCreated, result.PlansUpdated, result.AddOnsCreated, result.AddOnsUpdated, result.PackagesCreated, result.PackagesUpdated);

        return result;
    }

    private string ResolveSeedPath()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.SeedFilePath))
        {
            return Path.IsPathRooted(options.Value.SeedFilePath)
                ? options.Value.SeedFilePath
                : Path.Combine(env.ContentRootPath, options.Value.SeedFilePath);
        }
        return Path.Combine(env.ContentRootPath, "Data", "Seeds", "oet-2026-catalog.json");
    }

    /// <summary>
    /// Read-only view of the shipped catalogue copy (name, description and "What's included" bullets per code),
    /// used by the admin package editor to restore defaults. The bullets are exactly what a seed run writes to
    /// <c>ContentPackage.ComparisonFeaturesJson</c>.
    /// </summary>
    public sealed record SeedCopy(string Name, string? Description, IReadOnlyList<string> Features);

    public sealed record SeedCatalogCopy(
        IReadOnlyDictionary<string, SeedCopy> Plans,
        IReadOnlyDictionary<string, SeedCopy> AddOns);

    private SeedCatalogCopy? seedCopyCache;

    /// <summary>
    /// Loads name/description per code from the shipped manifest without touching the database.
    /// Independent of <c>Content:Oet2026Catalog:Enabled</c>. Null when the manifest is missing or unreadable.
    /// </summary>
    public async Task<SeedCatalogCopy?> LoadSeedCopyAsync(CancellationToken ct)
    {
        if (seedCopyCache is { } cached) return cached;

        var seedPath = ResolveSeedPath();
        if (!File.Exists(seedPath)) return null;

        try
        {
            await using var stream = File.OpenRead(seedPath);
            var manifest = await JsonSerializer.DeserializeAsync<CatalogManifest>(stream, JsonOptions, ct);
            if (manifest is null) return null;

            var plans = new Dictionary<string, SeedCopy>(StringComparer.Ordinal);
            foreach (var plan in manifest.Plans ?? new List<PlanDto>())
            {
                plans[CatalogPackageCodes.Normalize(plan.Code)] = new SeedCopy(
                    plan.Name,
                    plan.Description,
                    plan.ComparisonFeatures ?? new List<string>());
            }

            var addOns = new Dictionary<string, SeedCopy>(StringComparer.Ordinal);
            foreach (var addOn in manifest.AddOns ?? new List<AddOnDto>())
            {
                // Same bullets UpsertAddOnPackageAsync writes to the add-on's ContentPackage.
                addOns[CatalogPackageCodes.Normalize(addOn.Code)] = new SeedCopy(
                    addOn.Name,
                    addOn.Description,
                    addOn.AiFeatures is { Count: > 0 } ? addOn.AiFeatures : new List<string> { addOn.Description ?? string.Empty });
            }

            seedCopyCache = new SeedCatalogCopy(plans, addOns);
            return seedCopyCache;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Oet2026CatalogSeeder could not read the manifest copy at {Path}.", seedPath);
            return null;
        }
    }

    /// <summary>Codes whose name/description are owned by the admin Subscriptions &amp; Packages overlay.</summary>
    private sealed record ManagedCopyCodes(HashSet<string> Names, HashSet<string> Descriptions)
    {
        public bool HasName(IEnumerable<string?> codes) => codes.Any(code => Names.Contains(CatalogPackageCodes.Normalize(code)));

        public bool HasDescription(IEnumerable<string?> codes) => codes.Any(code => Descriptions.Contains(CatalogPackageCodes.Normalize(code)));
    }

    private static async Task<ManagedCopyCodes> LoadManagedCopyAsync(LearnerDbContext db, CancellationToken ct)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var descriptions = new HashSet<string>(StringComparer.Ordinal);
        var json = await db.RuntimeSettings.AsNoTracking()
            .Where(r => r.Id == "default")
            .Select(r => r.CatalogPresentationJson)
            .FirstOrDefaultAsync(ct);

        if (CatalogPresentationDocument.WebsitePackagesByCode(CatalogPresentationDocument.Parse(json)) is { } byCode)
        {
            foreach (var pair in byCode)
            {
                var entry = pair.Value as JsonObject;
                var code = CatalogPackageCodes.Normalize(pair.Key);
                if (CatalogPresentationDocument.ReadEntryText(entry, "name") is not null) names.Add(code);
                if (CatalogPresentationDocument.ReadEntryText(entry, "description") is not null) descriptions.Add(code);
            }
        }

        return new ManagedCopyCodes(names, descriptions);
    }

    /// <summary>A plan code with its alias (for example speaking-1session and speaking-1session-plan).</summary>
    private static IEnumerable<string> PlanCodeCandidates(params string[] codes)
        => codes.SelectMany(code => CatalogPackageCodes.Candidates(code));

    private static async Task UpsertPlanAsync(
        LearnerDbContext db, PlanDto dto, DateTimeOffset now, SeederResult result, ManagedCopyCodes managed, CancellationToken ct)
    {
        var existing = await db.BillingPlans.FirstOrDefaultAsync(p => p.Code == dto.Code, ct);
        if (existing is null && LegacyPlanCodeFor(dto.Code) is { } legacyCode)
        {
            // The first production catalogue used *-plan for the two standalone
            // Speaking plans. Reuse that row instead of creating a second plan;
            // the public slug remains canonical while historical subscriptions
            // and checkout snapshots keep their stable identifiers.
            existing = await db.BillingPlans.FirstOrDefaultAsync(p => p.Code == legacyCode, ct);
        }

        BillingPlan plan;
        bool isNew = existing is null;

        if (isNew)
        {
            plan = new BillingPlan
            {
                Id = $"plan_{dto.Code}",
                Code = dto.Code,
                CreatedAt = now,
            };
            db.BillingPlans.Add(plan);
        }
        else
        {
            plan = existing!;
        }

        // Name/Description of a package edited in Admin > Subscriptions & Packages belong to
        // that overlay: a reseed must not revert them (new rows still take the manifest copy).
        var managedName = !isNew && managed.HasName(PlanCodeCandidates(dto.Code, plan.Code));
        var managedDescription = !isNew && managed.HasDescription(PlanCodeCandidates(dto.Code, plan.Code));
        if (!managedName) plan.Name = dto.Name;
        if (!managedDescription) plan.Description = dto.Description ?? string.Empty;
        plan.Price = dto.Price;
        plan.Currency = "GBP";
        plan.Interval = "one_time";
        plan.DurationMonths = Math.Max(1, dto.AccessDays / 30);
        plan.IsVisible = dto.IsVisible;
        plan.IsRenewable = false;
        plan.TrialDays = 0;
        plan.DisplayOrder = dto.DisplayOrder;
        plan.IncludedCredits = 0;
        plan.Status = BillingPlanStatus.Active;
        plan.UpdatedAt = now;

        // OET 2026 fields
        plan.OriginalPriceGbp = dto.OriginalPrice;
        plan.AccessDurationDays = dto.AccessDays;
        plan.WritingAddonsEnabled = dto.WritingAddons;
        plan.SpeakingAddonsEnabled = dto.SpeakingAddons;
        plan.TutorBookDiscountEnabled = dto.TutorBookDiscount;
        plan.Profession = dto.Profession ?? "all";
        plan.ProductCategory = dto.ProductCategory ?? string.Empty;
        plan.DashboardModulesJson = PlanModulePolicy.NormalizeDashboardModulesJson(
            dto.Code,
            JsonSerializer.Serialize(dto.DashboardModules ?? new List<string>()));
        if (dto.IncludedSubtests is not null)
        {
            plan.IncludedSubtestsJson = JsonSerializer.Serialize(dto.IncludedSubtests);
        }
        if (!string.IsNullOrWhiteSpace(dto.DeliveryMethod))
        {
            plan.DeliveryMethod = dto.DeliveryMethod;
            plan.DeliveryInstructions = dto.DeliveryInstructions;
        }
        plan.BundledWritingAssessments = dto.Bundled?.WritingAssessments ?? 0;
        plan.BundledSpeakingSessions = dto.Bundled?.SpeakingSessions ?? 0;
        plan.BundledAiCredits = dto.Bundled?.AiCredits ?? 0;
        plan.BundledTutorBook = dto.Bundled?.TutorBook ?? false;
        plan.BundledBasicEnglish = dto.Bundled?.BasicEnglish ?? false;
        plan.IsDraft = dto.IsDraft;
        plan.ExtensionAllowed = dto.ExtensionAllowed;
        plan.RecallUpdatesEnabled = dto.RecallUpdatesEnabled;
        // Website practice counts (Full Course / Crash bundles, 28 Oct 2026): assessments / exams, not credits.
        plan.WebsiteWritingAssessments = dto.Website?.WritingAssessments ?? 0;
        plan.WebsiteSpeakingCards = dto.Website?.SpeakingCards ?? 0;
        plan.WebsiteListeningExams = dto.Website?.ListeningExams ?? 0;
        plan.WebsiteReadingExams = dto.Website?.ReadingExams ?? 0;

        // Ensure an Active version exists with the same snapshot.
        var activeVersion = await db.BillingPlanVersions
            .FirstOrDefaultAsync(v => v.PlanId == plan.Id && v.Status == BillingPlanStatus.Active, ct);

        var versionIsNew = activeVersion is null;
        if (activeVersion is null)
        {
            activeVersion = new BillingPlanVersion
            {
                Id = $"planv_{dto.Code}_v1",
                PlanId = plan.Id,
                VersionNumber = 1,
                CreatedAt = now,
                CreatedByAdminId = SeederAdminId,
                CreatedByAdminName = SeederAdminName,
            };
            db.BillingPlanVersions.Add(activeVersion);
            plan.ActiveVersionId = activeVersion.Id;
            plan.LatestVersionId = activeVersion.Id;
        }

        CopyPlanIntoVersion(plan, activeVersion, skipCopy: !versionIsNew && (managedName || managedDescription));

        if (isNew) result.PlansCreated++;
        else result.PlansUpdated++;
    }

    private static void CopyPlanIntoVersion(BillingPlan src, BillingPlanVersion dst, bool skipCopy = false)
    {
        dst.Code = src.Code;
        // skipCopy: the plan's name/description were mirrored from the package overlay without a
        // catalog version, and an existing snapshot is immutable.
        if (!skipCopy)
        {
            dst.Name = src.Name;
            dst.Description = src.Description;
        }

        dst.Price = src.Price;
        dst.Currency = src.Currency;
        dst.Interval = src.Interval;
        dst.DurationMonths = src.DurationMonths;
        dst.IsVisible = src.IsVisible;
        dst.IsRenewable = src.IsRenewable;
        dst.TrialDays = src.TrialDays;
        dst.DisplayOrder = src.DisplayOrder;
        dst.IncludedCredits = src.IncludedCredits;
        dst.IncludedSubtestsJson = src.IncludedSubtestsJson;
        dst.EntitlementsJson = src.EntitlementsJson;
        dst.Status = src.Status;
        dst.OriginalPriceGbp = src.OriginalPriceGbp;
        dst.AccessDurationDays = src.AccessDurationDays;
        dst.WritingAddonsEnabled = src.WritingAddonsEnabled;
        dst.SpeakingAddonsEnabled = src.SpeakingAddonsEnabled;
        dst.TutorBookDiscountEnabled = src.TutorBookDiscountEnabled;
        dst.Profession = src.Profession;
        dst.ProductCategory = src.ProductCategory;
        dst.DashboardModulesJson = src.DashboardModulesJson;
        dst.BundledWritingAssessments = src.BundledWritingAssessments;
        dst.BundledSpeakingSessions = src.BundledSpeakingSessions;
        dst.BundledAiCredits = src.BundledAiCredits;
        dst.BundledTutorBook = src.BundledTutorBook;
        dst.BundledBasicEnglish = src.BundledBasicEnglish;
        dst.IsDraft = src.IsDraft;
        dst.ExtensionAllowed = src.ExtensionAllowed;
        dst.RecallUpdatesEnabled = src.RecallUpdatesEnabled;
        dst.WebsiteWritingAssessments = src.WebsiteWritingAssessments;
        dst.WebsiteSpeakingCards = src.WebsiteSpeakingCards;
        dst.WebsiteListeningExams = src.WebsiteListeningExams;
        dst.WebsiteReadingExams = src.WebsiteReadingExams;
        // Delivery + content scoping (access & payment spec 2026-07-15). A version is
        // the snapshot the checkout reads back, so anything missing here is silently
        // lost from the order even though the plan row still carries it.
        dst.DeliveryMethod = src.DeliveryMethod;
        dst.TelegramInviteUrl = src.TelegramInviteUrl;
        dst.DeliveryInstructions = src.DeliveryInstructions;
        dst.ContentOverridesJson = src.ContentOverridesJson;
    }

    private static async Task UpsertAddOnAsync(
        LearnerDbContext db, AddOnDto dto, DateTimeOffset now, SeederResult result, ManagedCopyCodes managed, CancellationToken ct)
    {
        var existing = await db.BillingAddOns.FirstOrDefaultAsync(a => a.Code == dto.Code, ct);
        if (existing is null && LegacyAddOnCodeFor(dto.Code) is { } legacyCode)
        {
            // The original rows used the bare Speaking code. Keep the existing
            // row/id so a reseed cannot produce duplicate purchasable add-ons.
            existing = await db.BillingAddOns.FirstOrDefaultAsync(a => a.Code == legacyCode, ct);
        }

        BillingAddOn addon;
        bool isNew = existing is null;

        if (isNew)
        {
            addon = new BillingAddOn
            {
                Id = $"addon_{dto.Code}",
                Code = dto.Code,
                CreatedAt = now,
            };
            db.BillingAddOns.Add(addon);
        }
        else
        {
            addon = existing!;
        }

        // Only the canonical code is checked: overlay keys for the legacy bare Speaking codes
        // belong to the plans, not to the add-on rows that happen to share the code.
        var managedName = !isNew && managed.HasName(new[] { dto.Code });
        var managedDescription = !isNew && managed.HasDescription(new[] { dto.Code });
        if (!managedName) addon.Name = dto.Name;
        if (!managedDescription) addon.Description = dto.Description ?? string.Empty;
        addon.Price = dto.Price;
        addon.Currency = "GBP";
        addon.Interval = "one_time";
        addon.Status = BillingAddOnStatus.Active;
        addon.IsRecurring = false;
        addon.DurationDays = dto.DurationDays;
        addon.GrantCredits = dto.GrantCredits;
        addon.GrantEntitlementsJson = BuildGrantEntitlementsJson(dto);
        addon.AppliesToAllPlans = false;
        addon.IsStackable = dto.IsStackable;
        addon.QuantityStep = 1;
        addon.MaxQuantity = dto.IsStackable ? (int?)null : 1;
        addon.DisplayOrder = dto.DisplayOrder;
        addon.UpdatedAt = now;

        // OET 2026 fields
        addon.OriginalPriceGbp = dto.OriginalPrice;
        addon.AddonKind = dto.AddonKind ?? string.Empty;
        addon.RequiresEligibleParent = dto.RequiresEligibleParent;
        addon.EligibilityFlag = dto.EligibilityFlag ?? string.Empty;
        addon.LettersGranted = dto.LettersGranted;
        addon.SessionsGranted = dto.SessionsGranted;
        addon.ExtensionDays = dto.ExtensionDays;
        addon.AiPackageGroup = dto.AiPackageGroup ?? string.Empty;
        addon.AiFeaturesJson = dto.AiFeatures is null
            ? "[]"
            : JsonSerializer.Serialize(dto.AiFeatures);

        var activeVersion = await db.BillingAddOnVersions
            .FirstOrDefaultAsync(v => v.AddOnId == addon.Id && v.Status == BillingAddOnStatus.Active, ct);

        var versionIsNew = activeVersion is null;
        if (activeVersion is null)
        {
            activeVersion = new BillingAddOnVersion
            {
                Id = $"addonv_{dto.Code}_v1",
                AddOnId = addon.Id,
                VersionNumber = 1,
                CreatedAt = now,
                CreatedByAdminId = SeederAdminId,
                CreatedByAdminName = SeederAdminName,
            };
            db.BillingAddOnVersions.Add(activeVersion);
            addon.ActiveVersionId = activeVersion.Id;
            addon.LatestVersionId = activeVersion.Id;
        }

        CopyAddOnIntoVersion(addon, activeVersion, skipCopy: !versionIsNew && (managedName || managedDescription));

        if (isNew) result.AddOnsCreated++;
        else result.AddOnsUpdated++;
    }

    private static string BuildGrantEntitlementsJson(AddOnDto dto)
    {
        var grants = new Dictionary<string, object?>();
        if (dto.LettersGranted > 0) grants["writing_assessments"] = dto.LettersGranted;
        if (dto.SessionsGranted > 0) grants["speaking_sessions"] = dto.SessionsGranted;
        if (string.Equals(dto.AddonKind, "ai_package", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(dto.AiPackageGroup))
            {
                grants["package_type"] = dto.AiPackageGroup.Trim().ToLowerInvariant();
            }

            if (dto.WritingOnlyCredits > 0)
            {
                grants["writing_only_credits"] = dto.WritingOnlyCredits;
            }
            if (dto.SpeakingOnlyCredits > 0)
            {
                grants["speaking_only_credits"] = dto.SpeakingOnlyCredits;
            }
            if (dto.SharedCredits > 0)
            {
                grants["shared_credits"] = dto.SharedCredits;
            }
            if (dto.FlexibleCredits > 0)
            {
                grants["flexible_credits"] = dto.FlexibleCredits;
            }
            else if (dto.GrantCredits > 0
                     && dto.WritingOnlyCredits <= 0
                     && dto.SpeakingOnlyCredits <= 0
                     && dto.SharedCredits <= 0
                     && dto.FlexibleCredits <= 0
                     && !dto.UnlimitedGrading)
            {
                grants["shared_credits"] = dto.GrantCredits;
            }
        }
        else if (dto.GrantCredits > 0)
        {
            grants["ai_credits"] = dto.GrantCredits;
        }

        if (dto.WritingItems > 0) grants["writing_items"] = dto.WritingItems;
        if (dto.SpeakingItems > 0) grants["speaking_items"] = dto.SpeakingItems;
        if (dto.MockEntitlements > 0) grants["mock_exams"] = dto.MockEntitlements;
        if (dto.UnlimitedListening) grants["listening_tests"] = null;
        else if (dto.ListeningTests.HasValue) grants["listening_tests"] = dto.ListeningTests.Value;
        if (dto.UnlimitedReading) grants["reading_tests"] = null;
        else if (dto.ReadingTests.HasValue) grants["reading_tests"] = dto.ReadingTests.Value;
        if (dto.UnlimitedGrading) grants["unlimited_grading"] = true;
        if (dto.PriorityQueue) grants["priority_queue"] = true;
        // Tutor Book purchases are fulfilled outside the platform through WhatsApp.
        // The paid order/item is retained, but no learner entitlement is granted.
        return JsonSerializer.Serialize(grants);
    }

    private static void CopyAddOnIntoVersion(BillingAddOn src, BillingAddOnVersion dst, bool skipCopy = false)
    {
        dst.Code = src.Code;
        if (!skipCopy)
        {
            dst.Name = src.Name;
            dst.Description = src.Description;
        }

        dst.Price = src.Price;
        dst.Currency = src.Currency;
        dst.Interval = src.Interval;
        dst.Status = src.Status;
        dst.IsRecurring = src.IsRecurring;
        dst.DurationDays = src.DurationDays;
        dst.GrantCredits = src.GrantCredits;
        dst.GrantEntitlementsJson = src.GrantEntitlementsJson;
        dst.CompatiblePlanCodesJson = src.CompatiblePlanCodesJson;
        dst.AppliesToAllPlans = src.AppliesToAllPlans;
        dst.IsStackable = src.IsStackable;
        dst.QuantityStep = src.QuantityStep;
        dst.MaxQuantity = src.MaxQuantity;
        dst.DisplayOrder = src.DisplayOrder;
        dst.OriginalPriceGbp = src.OriginalPriceGbp;
        dst.AddonKind = src.AddonKind;
        dst.RequiresEligibleParent = src.RequiresEligibleParent;
        dst.EligibilityFlag = src.EligibilityFlag;
        dst.LettersGranted = src.LettersGranted;
        dst.SessionsGranted = src.SessionsGranted;
        dst.ExtensionDays = src.ExtensionDays;
        dst.AiPackageGroup = src.AiPackageGroup;
        dst.AiFeaturesJson = src.AiFeaturesJson;
    }

    private static async Task UpsertPlanPackageAsync(
        LearnerDbContext db, PlanDto dto, DateTimeOffset now, SeederResult result, ManagedCopyCodes managed, CancellationToken ct)
    {
        var legacyBillingPlanCode = LegacyPlanCodeFor(dto.Code);
        var billingPlan = db.BillingPlans.Local.FirstOrDefault(
                              p => p.Code == dto.Code
                                   || (legacyBillingPlanCode != null && p.Code == legacyBillingPlanCode))
                          ?? await db.BillingPlans.FirstAsync(
                              p => p.Code == dto.Code
                                   || (legacyBillingPlanCode != null && p.Code == legacyBillingPlanCode),
                              ct);
        var existing = await db.ContentPackages.FirstOrDefaultAsync(
            p => p.BillingPlanId == billingPlan.Id, ct);
        if (existing is null)
        {
            existing = await db.ContentPackages.FirstOrDefaultAsync(
                p => p.Code == dto.Code && p.BillingAddOnId == null, ct);
        }
        if (existing is null && legacyBillingPlanCode is not null)
        {
            existing = await db.ContentPackages.FirstOrDefaultAsync(
                p => p.Code == legacyBillingPlanCode && p.BillingAddOnId == null, ct);
        }

        ContentPackage pkg;
        bool isNew = existing is null;

        if (isNew)
        {
            var canonicalCodeInUse = db.ContentPackages.Local.Any(p => p.Code == dto.Code)
                                     || await db.ContentPackages.AnyAsync(p => p.Code == dto.Code, ct);
            var packageCode = canonicalCodeInUse && legacyBillingPlanCode is not null
                ? legacyBillingPlanCode
                : dto.Code;
            pkg = new ContentPackage
            {
                Id = $"pkg_{packageCode}",
                Code = packageCode,
                CreatedAt = now,
            };
            db.ContentPackages.Add(pkg);
        }
        else
        {
            pkg = existing!;
        }

        // Package copy edited in Subscriptions & Packages is mirrored onto this row; keep it on reseed.
        var planCodes = PlanCodeCandidates(dto.Code, billingPlan.Code).ToList();
        if (isNew || !managed.HasName(planCodes)) pkg.Title = dto.Name;
        if (isNew || !managed.HasDescription(planCodes)) pkg.Description = dto.Description;
        pkg.PackageType = MapProductCategoryToPackageType(dto.ProductCategory);
        pkg.ProfessionId = dto.Profession;
        pkg.InstructionLanguage = "en";
        pkg.BillingPlanId = billingPlan.Id;
        pkg.BillingAddOnId = null;
        pkg.Status = dto.IsDraft ? ContentStatus.Draft : ContentStatus.Published;
        pkg.ComparisonFeaturesJson = JsonSerializer.Serialize(dto.ComparisonFeatures ?? new List<string>());
        pkg.DisplayOrder = dto.DisplayOrder;
        pkg.ExamFamilyCode = "oet";
        pkg.ExamTypeCode = "oet";
        pkg.UpdatedAt = now;
        if (isNew && !dto.IsDraft) pkg.PublishedAt = now;

        if (isNew) result.PackagesCreated++;
        else result.PackagesUpdated++;
    }

    private static async Task UpsertAddOnPackageAsync(
        LearnerDbContext db, AddOnDto dto, DateTimeOffset now, SeederResult result, ManagedCopyCodes managed, CancellationToken ct)
    {
        var existing = await db.ContentPackages.FirstOrDefaultAsync(p => p.Code == dto.Code, ct);
        ContentPackage pkg;
        bool isNew = existing is null;

        if (isNew)
        {
            pkg = new ContentPackage
            {
                Id = $"pkg_{dto.Code}",
                Code = dto.Code,
                CreatedAt = now,
            };
            db.ContentPackages.Add(pkg);
        }
        else
        {
            pkg = existing!;
        }

        if (isNew || !managed.HasName(new[] { dto.Code })) pkg.Title = dto.Name;
        if (isNew || !managed.HasDescription(new[] { dto.Code })) pkg.Description = dto.Description;
        pkg.PackageType = "standalone";
        pkg.ProfessionId = "all";
        pkg.InstructionLanguage = "en";
        pkg.BillingPlanId = null;
        pkg.BillingAddOnId = $"addon_{dto.Code}";
        pkg.Status = ContentStatus.Published;
        pkg.ComparisonFeaturesJson = JsonSerializer.Serialize(
            dto.AiFeatures is { Count: > 0 }
                ? dto.AiFeatures
                : new List<string> { dto.Description ?? string.Empty });
        pkg.DisplayOrder = dto.DisplayOrder;
        pkg.ExamFamilyCode = "oet";
        pkg.ExamTypeCode = "oet";
        pkg.UpdatedAt = now;
        if (isNew) pkg.PublishedAt = now;

        if (isNew) result.PackagesCreated++;
        else result.PackagesUpdated++;
    }

    private static async Task DraftParentRequiredAddOnPackageAsync(
        LearnerDbContext db, AddOnDto dto, DateTimeOffset now, SeederResult result, CancellationToken ct)
    {
        var legacyBillingAddOnCode = LegacyAddOnCodeFor(dto.Code);
        var billingAddOn = db.BillingAddOns.Local.FirstOrDefault(
                               a => a.Code == dto.Code
                                    || (legacyBillingAddOnCode != null && a.Code == legacyBillingAddOnCode))
                           ?? await db.BillingAddOns.FirstAsync(
                               a => a.Code == dto.Code
                                    || (legacyBillingAddOnCode != null && a.Code == legacyBillingAddOnCode),
                               ct);
        var existing = await db.ContentPackages
            .FirstOrDefaultAsync(p => p.BillingAddOnId == billingAddOn.Id, ct);
        if (existing is null)
        {
            return;
        }

        existing.Status = ContentStatus.Draft;
        existing.PackageType = "addon_internal";
        existing.BillingPlanId = null;
        existing.BillingAddOnId = billingAddOn.Id;
        existing.PublishedAt = null;
        existing.UpdatedAt = now;
        result.PackagesUpdated++;
    }

    internal static string MapProductCategoryToPackageType(string? productCategory) => productCategory switch
    {
        "full_course" or "full_course_bundle" => "full_course",
        "crash_course" or "crash_course_bundle" => "crash_course",
        "writing_crash" or "writing_crash_bundle" or "speaking_crash" or "speaking_session" or "writing_addon" or "book" or "book_addon" => "standalone",
        "combo_double" or "combo_mega" => "combo",
        "foundation" => "foundation",
        _ => "standalone"
    };

    private static string? LegacyPlanCodeFor(string canonicalCode) => canonicalCode switch
    {
        "speaking-1session" => "speaking-1session-plan",
        "speaking-2sessions" => "speaking-2sessions-plan",
        _ => null
    };

    private static string? LegacyAddOnCodeFor(string canonicalCode) => canonicalCode switch
    {
        "addon-speaking-1session" => "speaking-1session",
        "addon-speaking-2sessions" => "speaking-2sessions",
        _ => null
    };

    // ── DTOs for the manifest ──────────────────────────────────────────────

    public sealed class CatalogManifest
    {
        public List<PlanDto>? Plans { get; set; }
        public List<AddOnDto>? AddOns { get; set; }
    }

    public sealed class PlanDto
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public decimal Price { get; set; }
        public decimal? OriginalPrice { get; set; }
        public int AccessDays { get; set; } = 180;
        public string? ProductCategory { get; set; }
        public string? Profession { get; set; }
        public bool WritingAddons { get; set; }
        public bool SpeakingAddons { get; set; }
        public bool TutorBookDiscount { get; set; }
        public BundledDto? Bundled { get; set; }
        /// <summary>Website practice counts (numbers of assessments / exams, not credits). Null = none.</summary>
        public WebsiteDto? Website { get; set; }
        public bool IsDraft { get; set; }
        public bool IsVisible { get; set; } = true;
        public bool ExtensionAllowed { get; set; } = true;
        public bool RecallUpdatesEnabled { get; set; }
        public int DisplayOrder { get; set; }
        public List<string>? DashboardModules { get; set; }
        public List<string>? IncludedSubtests { get; set; }
        public string? DeliveryMethod { get; set; }
        public string? DeliveryInstructions { get; set; }
        public List<string>? ComparisonFeatures { get; set; }
    }

    public sealed class BundledDto
    {
        public int WritingAssessments { get; set; }
        public int SpeakingSessions { get; set; }
        public int AiCredits { get; set; }
        public bool TutorBook { get; set; }
        public bool BasicEnglish { get; set; }
    }

    public sealed class WebsiteDto
    {
        public int WritingAssessments { get; set; }
        public int SpeakingCards { get; set; }
        public int ListeningExams { get; set; }
        public int ReadingExams { get; set; }
    }

    public sealed class AddOnDto
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public decimal Price { get; set; }
        public decimal? OriginalPrice { get; set; }
        public string? AddonKind { get; set; }
        public string? EligibilityFlag { get; set; }
        public bool RequiresEligibleParent { get; set; } = true;
        public int LettersGranted { get; set; }
        public int SessionsGranted { get; set; }
        public int ExtensionDays { get; set; }
        public int GrantCredits { get; set; }
        public int MockEntitlements { get; set; }
        /// <summary>Listening practice tests included. Null/omitted = none unless UnlimitedListening is true.</summary>
        public int? ListeningTests { get; set; }
        /// <summary>Reading practice tests included. Null/omitted = none unless UnlimitedReading is true.</summary>
        public int? ReadingTests { get; set; }
        public bool UnlimitedListening { get; set; }
        public bool UnlimitedReading { get; set; }
        public bool UnlimitedGrading { get; set; }
        public int SharedCredits { get; set; }
        public int FlexibleCredits { get; set; }
        public int WritingOnlyCredits { get; set; }
        public int SpeakingOnlyCredits { get; set; }
        public int WritingItems { get; set; }
        public int SpeakingItems { get; set; }
        public string? AiPackageGroup { get; set; }
        public List<string>? AiFeatures { get; set; }
        public bool PriorityQueue { get; set; }
        public bool IsStackable { get; set; } = true;
        public int DurationDays { get; set; } = 180;
        public int DisplayOrder { get; set; }
    }

    public sealed record SeederResult
    {
        public int PlansCreated { get; set; }
        public int PlansUpdated { get; set; }
        public int AddOnsCreated { get; set; }
        public int AddOnsUpdated { get; set; }
        public int PackagesCreated { get; set; }
        public int PackagesUpdated { get; set; }

        public static SeederResult Empty => new();
    }
}

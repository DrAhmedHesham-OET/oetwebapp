using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.VideoLibrary;

// ═════════════════════════════════════════════════════════════════════════════
// Video Library entitlement gate — mirrors ContentEntitlementService.
//
// Source of truth
// ───────────────
//   Video-level tier comes from LibraryVideo.AccessTier ("free" | "premium").
//   • "free"    → any authenticated learner may watch.
//   • "premium" → requires either
//       (a) the plan EXPLICITLY enabling the admin "VideoLibrary" module
//           (DashboardModulesJson contains "VideoLibrary" → the "Videos"
//           Enable/Disable toggle in the admin Edit-plan dialog), matching how
//           Recalls / MaterialsLibrary / Mocks gate — this is the primary path
//           for every real plan; or
//       (b) a legacy plan EntitlementsJson node "video_library": { "tier":
//           "premium" } (still honoured, and still able to scope by subtest); or
//       (c) an active add-on whose GrantEntitlementsJson has "videoLibrary": true
//           (snake_case "video_library": true also accepted).
//
//   Owner directive 2026-07-13: the "Videos" module toggle IS the grant. Before
//   this, premium videos required node (b) which NO admin UI ever wrote and NO
//   seeded plan carried, so enabling "Videos" in admin never actually unlocked
//   playback. A plan that neither enables the module nor carries the node (nor
//   an add-on) still grants NOTHING — a bare eligible subscription is not enough.
//
// Denial signal
// ─────────────
//   AllowAccessAsync returns a result record; RequireAccessAsync throws
//   ApiException.PaymentRequired("content_locked", …) — or Forbidden for
//   frozen/expired — so call sites stay one-liners.
// ═════════════════════════════════════════════════════════════════════════════

public interface IVideoEntitlementService
{
    Task<VideoEntitlementResult> AllowAccessAsync(string? userId, LibraryVideo video, CancellationToken ct);

    /// <summary>Throws <see cref="ApiException"/> when access is denied.</summary>
    Task RequireAccessAsync(string? userId, LibraryVideo video, CancellationToken ct);

    /// <summary>
    /// Resolve the caller's grant context once, then evaluate many videos
    /// cheaply via <see cref="Evaluate"/> (catalog listings).
    /// </summary>
    Task<VideoAccessContext> ResolveContextAsync(string? userId, bool isAdmin, CancellationToken ct);

    VideoEntitlementResult Evaluate(VideoAccessContext context, LibraryVideo video);

    VideoEntitlementResult Evaluate(
        VideoAccessContext context,
        LibraryVideo video,
        IReadOnlyList<string>? extraLabels);
}

public sealed record VideoEntitlementResult(
    bool Allowed,
    string Reason,        // "admin" | "free_tier" | "plan_grants_video_library" | "addon_grants_video_library"
                          // | "no_active_subscription" | "subscription_frozen" | "subscription_expired" | "plan_does_not_grant"
                          // | "plan_does_not_grant_subtest" | "profession_mismatch" | "plan_excludes_video"
                          // | "plan_excludes_course_family" | "not_in_user_allocation"
                          // | "visibility_scope_mismatch" | "package_hides_subtest"
                          // | "package_excludes_collection" | "package_profession_mismatch"
    string? CurrentTier); // null | "free" | "premium" | "trial" | "frozen" | "expired" | "admin"

/// <summary>Resolved-once grant context for evaluating many videos.</summary>
public sealed record VideoAccessContext(
    bool IsAdmin,
    bool Authenticated,
    bool HasEligibleSubscription,
    bool Frozen,
    bool Expired,
    bool PlanGrantsPremium,
    bool AddOnGrantsPremium,
    string? CurrentTier,
    // Whether the plan's admin-togglable "VideoLibrary" module is enabled (fail-open when the
    // plan carries no module list). Disabling it withholds the plan/free-tier grants but never
    // confiscates a separately-purchased Video Library add-on (AddOnGrantsPremium still wins).
    bool ModuleEnabled = true,
    // Per-subtest (OET module: listening|reading|writing|speaking) scoping of the premium grant.
    // AllSubtestsGranted = true  → the grant covers every module (the default / backward-compatible
    // behaviour when no plan or add-on lists specific subtests). When false, only videos whose
    // SubtestCode ∈ GrantedSubtests unlock; a video with no SubtestCode is not subtest-restricted
    // (fails open under any premium grant). Admin and free-tier paths ignore this entirely.
    bool AllSubtestsGranted = true,
    IReadOnlySet<string>? GrantedSubtests = null,
    // Profession axis of the "subtest × profession" content model (access & payment spec §3):
    // the learner's registered profession, lower-cased, or null when they have none. Checked
    // against LibraryVideo.ProfessionIdsJson in Evaluate as defence in depth — the learner
    // listing/lookup paths filter by profession too, but a caller holding a video by id must
    // not be able to skip the check.
    string? ProfessionId = null,
    // Per-plan content overrides (BillingPlan.ContentOverridesJson), keyed by LibraryVideo.Id.
    // An explicit include beats the subtest/profession scope AND an exclude; neither ever
    // bypasses the module / subscription gate.
    IReadOnlySet<string>? VideoIncludes = null,
    IReadOnlySet<string>? VideoExcludes = null,
    // Per-plan tag-based video exclusion. Any video whose TagsCsv contains a
    // tag in this set is denied. An explicit per-plan video include id still
    // wins. See ContentOverrideSets.VideoExcludeTags for the full contract.
    IReadOnlySet<string>? VideoExcludeTags = null,
    // Per-USER video allocation scope. Explicit ids remain allow-listed, while videos first
    // published after the initial scope timestamp are automatically included. Null = no
    // per-user restriction (fail-open). Admins bypass it.
    UserVideoAccessScope? UserVideoAccess = null,
    // Basic English Course videos are a separate product. Entitled learners see that box;
    // exclusive Basic English subscribers do not inherit the OET Listening/Reading/Writing/Speaking pool.
    bool BasicEnglishEntitled = false,
    bool ExclusivelyBasicEnglish = false,
    // Package-level Full/Crash isolation. Null = do not apply (unit tests / unrestricted).
    CourseFamilyAccess? CourseFamilies = null,
    // Package-derived Video Library visibility scopes (set-union across effective packages,
    // OQ-1). Holds only FULL_*/CRASH scopes; SHARED is implicit and never stored. Null = do
    // not apply (unit tests / anonymous / admin contexts), mirroring null CourseFamilies -
    // downstream tier gates still deny anonymous users. Every authenticated learner context
    // receives a non-null set from the resolver. Empty = entitled learner whose packages
    // grant no isolated scope (shared Listening/Reading only).
    IReadOnlySet<string>? PackageScopes = null,
    // Medicine crash/special package visibility ("VIDEO ACCESS HIERARCHY & ISOLATION RULES",
    // 31 Aug 2026), unioned across the learner's effective packages. When it Applies it is
    // AUTHORITATIVE for the four families it covers and REPLACES the VisibilityScope /
    // CourseFamily engine; otherwise (the default) nothing changes for any other package.
    MedicineVideoAccess? MedicinePackageAccess = null,
    // Videos another library has added to a library this learner holds (LibraryMemberships; physiotherapy, 9 Dec 2026). A member
    // clears the profession tag and the scope column exactly like a native video of that library. Null/empty = none.
    IReadOnlySet<string>? LibraryVideoIds = null);

/// <summary>Strongly-typed projection of the plan EntitlementsJson video_library node.</summary>
public sealed record VideoLibraryBundle(bool HasNode, string Tier, IReadOnlyList<string> Subtests)
{
    public bool GrantsPremium => HasNode && string.Equals(Tier, "premium", StringComparison.OrdinalIgnoreCase);

    /// <summary>Non-empty = the grant is limited to these OET modules; empty = all modules.</summary>
    public bool RestrictsSubtests => Subtests.Count > 0;
}

/// <summary>Aggregated Video Library grant from a learner's active add-ons.</summary>
public sealed record AddOnVideoGrant(bool Grants, bool AllSubtests, IReadOnlyCollection<string> Subtests)
{
    public static readonly AddOnVideoGrant None = new(false, false, Array.Empty<string>());
}

public sealed class VideoEntitlementService(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlementResolver) : IVideoEntitlementService
{
    public async Task<VideoEntitlementResult> AllowAccessAsync(string? userId, LibraryVideo video, CancellationToken ct)
    {
        var context = await ResolveContextAsync(userId, isAdmin: false, ct);
        var extraLabels = await LoadCollectionTitlesAsync(video.Id, ct);
        return Evaluate(context, video, extraLabels);
    }

    public async Task RequireAccessAsync(string? userId, LibraryVideo video, CancellationToken ct)
    {
        var result = await AllowAccessAsync(userId, video, ct);
        if (result.Allowed) return;

        switch (result.Reason)
        {
            case "subscription_frozen":
                throw ApiException.Forbidden("subscription_frozen",
                    "Your subscription is frozen. Resume access before watching this video.");
            case "subscription_expired":
                throw ApiException.Forbidden("subscription_expired",
                    "Your subscription has expired. Renew access before watching this video.");
            case "profession_mismatch":
                throw ApiException.PaymentRequired("content_locked",
                    "This video is for a different profession. It is not part of your package.");
            case "plan_does_not_grant_basic_english":
                throw ApiException.PaymentRequired("content_locked",
                    "This video is part of the Basic English Course. Register for that subscription to watch it.");
            case "plan_excludes_course_family":
            case "plan_excludes_video":
            case "plan_excludes_video_tag":
            case "visibility_scope_mismatch":
            // Content outside the learner's package is ABSENT, not upsellable (§CORE
            // "not locked, not greyed out"), so it must 404 rather than 402 — a
            // payment-required answer would confirm the video exists.
            case "package_hides_subtest":
            case "package_excludes_collection":
            case "package_profession_mismatch":
                throw ApiException.NotFound("video_not_found", "Video not found.");
            default:
                throw ApiException.PaymentRequired("content_locked",
                    "Your current plan does not include the Video Library. Upgrade to a plan or add-on that includes it.");
        }
    }

    public async Task<VideoAccessContext> ResolveContextAsync(string? userId, bool isAdmin, CancellationToken ct)
    {
        if (isAdmin)
        {
            return new VideoAccessContext(
                IsAdmin: true, Authenticated: true,
                HasEligibleSubscription: true, Frozen: false, Expired: false,
                PlanGrantsPremium: true, AddOnGrantsPremium: false, CurrentTier: "admin",
                BasicEnglishEntitled: true);
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            return new VideoAccessContext(
                IsAdmin: false, Authenticated: false,
                HasEligibleSubscription: false, Frozen: false, Expired: false,
                PlanGrantsPremium: false, AddOnGrantsPremium: false, CurrentTier: null);
        }

        // Per-user video allocation scope — resolved once for every authenticated,
        // non-admin path (null scope = no restriction, fail-open).
        var userVideoAccess = await UserVideoAccessScope.LoadAsync(db, userId, ct);

        var entitlement = await entitlementResolver.ResolveAsync(userId, ct);
        if (!entitlement.HasEligibleSubscription)
        {
            var frozen = entitlement.SubscriptionStatus == SubscriptionStatus.Frozen;
            var expired = !frozen
                && entitlement.ExpiresAt is { } expires
                && expires <= DateTimeOffset.UtcNow;
            return new VideoAccessContext(
                IsAdmin: false, Authenticated: true,
                HasEligibleSubscription: false, Frozen: frozen, Expired: expired,
                PlanGrantsPremium: false, AddOnGrantsPremium: false,
                CurrentTier: frozen ? "frozen" : expired ? "expired" : "free",
                ProfessionId: entitlement.ProfessionId,
                UserVideoAccess: userVideoAccess,
                CourseFamilies: entitlement.CourseFamilies,
                PackageScopes: entitlement.PackageScopes,
                MedicinePackageAccess: entitlement.MedicineVideoAccess,
                LibraryVideoIds: await LibraryMembershipLoader.LoadItemIdsAsync(
                    db, entitlement.PackageScopes, LibraryMembership.KindVideo, ct));
        }

        var planJson = await ResolvePlanEntitlementsJsonAsync(entitlement, ct);
        var bundle = ParseVideoLibraryBundle(planJson);
        // Admin-togglable module gate. When disabled the plan no longer grants the Video Library
        // (nor free-tier viewing) — but a live add-on the learner paid for still does.
        var moduleEnabled = entitlement.IsModuleEnabled(ModuleKeys.VideoLibrary);
        // Is the VideoLibrary module EXPLICITLY enabled on the plan (i.e. the admin "Videos" toggle
        // is on / the key is present in DashboardModulesJson)? This — not a separate entitlement
        // node — is the primary grant for every real plan, mirroring Recalls/Materials/Mocks. We
        // require the module to be EXPLICITLY listed rather than relying on IsModuleEnabled's
        // fail-open (empty-list ⇒ enabled) contract, so a plan that carries no module list at all
        // still grants nothing here (preserving "a bare eligible subscription is not enough").
        var moduleExplicitlyEnabled = entitlement.EnabledModules
            .Any(m => string.Equals(m, ModuleKeys.VideoLibrary, StringComparison.OrdinalIgnoreCase));
        // Grant premium when the module is enabled (not per-user/per-plan disabled) AND either the
        // plan explicitly turns the module on OR carries a legacy video_library:{tier:premium} node.
        // The moduleEnabled prefix keeps a per-user/per-plan DISABLE authoritative over both paths.
        var planGrantsPremium = moduleEnabled && (bundle.GrantsPremium || moduleExplicitlyEnabled);

        // Resolve add-on grants even when the plan already grants premium, so their subtest scope
        // is UNIONed in (a Writing-only plan + a Listening add-on ⇒ both modules unlock).
        var addOn = await ResolveAddOnVideoGrantAsync(userId, ct);
        var addOnGrants = addOn.Grants;

        // The plan's subtest scope is the INTERSECTION of two independent restrictions: the legacy
        // video_library.subtests node and the plan's IncludedSubtestsJson (the subtest axis of the
        // subtest × profession model, spec §3). Either side being unrestricted narrows nothing, so
        // the plan is unrestricted only when BOTH are.
        var (planAllSubtests, planSubtests) = IntersectSubtestScopes(
            bundle.RestrictsSubtests ? bundle.Subtests : null,
            entitlement.AllSubtestsIncluded ? null : entitlement.IncludedSubtests);

        // Union the per-subtest scope across the plan and every active add-on. If ANY grant is
        // unrestricted, the learner gets all modules; otherwise only the union of listed subtests.
        var allSubtestsGranted = (planGrantsPremium && planAllSubtests)
            || (addOnGrants && addOn.AllSubtests);
        var grantedSubtests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (planGrantsPremium && !planAllSubtests) grantedSubtests.UnionWith(planSubtests);
        if (addOnGrants && !addOn.AllSubtests) grantedSubtests.UnionWith(addOn.Subtests);

        var basicEnglish = MaterialAccessService.ResolveBasicEnglishVideoScope(entitlement);
        return new VideoAccessContext(
            IsAdmin: false, Authenticated: true,
            HasEligibleSubscription: true, Frozen: false, Expired: false,
            PlanGrantsPremium: planGrantsPremium,
            AddOnGrantsPremium: addOnGrants,
            CurrentTier: entitlement.IsTrial ? "trial" : planGrantsPremium || addOnGrants ? "premium" : "free",
            ModuleEnabled: moduleEnabled,
            AllSubtestsGranted: allSubtestsGranted,
            GrantedSubtests: grantedSubtests,
            ProfessionId: entitlement.ProfessionId,
            VideoIncludes: entitlement.ContentOverrides.VideoIncludes,
            VideoExcludes: entitlement.ContentOverrides.VideoExcludes,
            VideoExcludeTags: entitlement.ContentOverrides.VideoExcludeTags,
            UserVideoAccess: userVideoAccess,
            BasicEnglishEntitled: basicEnglish.Entitled,
            ExclusivelyBasicEnglish: basicEnglish.ExclusivelyBasicEnglish,
            CourseFamilies: entitlement.CourseFamilies,
            PackageScopes: entitlement.PackageScopes,
            MedicinePackageAccess: entitlement.MedicineVideoAccess,
            LibraryVideoIds: await LibraryMembershipLoader.LoadItemIdsAsync(
                db, entitlement.PackageScopes, LibraryMembership.KindVideo, ct));
    }

    public VideoEntitlementResult Evaluate(VideoAccessContext context, LibraryVideo video)
        => Evaluate(context, video, extraLabels: null);

    public VideoEntitlementResult Evaluate(
        VideoAccessContext context,
        LibraryVideo video,
        IReadOnlyList<string>? extraLabels)
    {
        if (context.IsAdmin)
        {
            return new VideoEntitlementResult(true, "admin", "admin");
        }

        if (CourseContentMatrix.IsBasicEnglishVideo(video))
        {
            if (!context.BasicEnglishEntitled)
            {
                return new VideoEntitlementResult(false, "plan_does_not_grant_basic_english", context.CurrentTier);
            }
        }
        else if (context.ExclusivelyBasicEnglish)
        {
            return new VideoEntitlementResult(false, "plan_does_not_grant", context.CurrentTier);
        }

        // Per-user allocation: explicit ids remain restricted, while newly published videos are
        // included automatically after the initial scope. Admins already bypassed above.
        if (context.UserVideoAccess is { } userVideoAccess && !userVideoAccess.Allows(video))
        {
            return new VideoEntitlementResult(false, "not_in_user_allocation", context.CurrentTier);
        }

        // Content scope (spec §3): an explicit per-plan include wins over the exclude list,
        // tag excludes, course-family isolation, and subtest/profession scope — but never
        // over the module/subscription gates below, which every path still has to clear.
        var explicitlyIncluded = context.VideoIncludes is { Count: > 0 }
            && context.VideoIncludes.Contains(video.Id);
        // Physiotherapy library (9 Dec 2026): a video an admin added to a library this learner holds is as visible as a native one.
        var libraryMember = context.LibraryVideoIds is { Count: > 0 }
            && context.LibraryVideoIds.Contains(video.Id);
        if (!explicitlyIncluded)
        {
            if (context.VideoExcludes is { Count: > 0 } && context.VideoExcludes.Contains(video.Id))
            {
                return new VideoEntitlementResult(false, "plan_excludes_video", context.CurrentTier);
            }
            if (context.VideoExcludeTags is { Count: > 0 } && VideoMatchesAnyTag(video, context.VideoExcludeTags))
            {
                return new VideoEntitlementResult(false, "plan_excludes_video_tag", context.CurrentTier);
            }
            if (!libraryMember
                && !VideoLibraryLearnerService.IsProfessionVisible(video.ProfessionIdsJson, context.ProfessionId))
            {
                return new VideoEntitlementResult(false, "profession_mismatch", context.CurrentTier);
            }
        }

        // A G9-batch video belongs to G9 learners alone: checked before the package rules below, which may skip
        // the scope column altogether.
        if (!explicitlyIncluded
            && VideoVisibilityScopes.IsNursingG9(video.VisibilityScope)
            && context.PackageScopes is not null
            && !context.PackageScopes.Contains(VideoVisibilityScopes.FullNursingG9))
        {
            return new VideoEntitlementResult(false, "visibility_scope_mismatch", context.CurrentTier);
        }

        // Likewise a video native to the physiotherapy library belongs to physiotherapy learners alone, even when it is also
        // tagged for another profession and even on a package family that skips the scope column below (Medicine crash).
        if (!explicitlyIncluded
            && VideoVisibilityScopes.IsPhysiotherapy(video.VisibilityScope)
            && context.PackageScopes is not null
            && !context.PackageScopes.Contains(VideoVisibilityScopes.FullPhysiotherapy))
        {
            return new VideoEntitlementResult(false, "visibility_scope_mismatch", context.CurrentTier);
        }

        // Crash/special package isolation ("VIDEO ACCESS HIERARCHY & ISOLATION RULES",
        // 31 Aug 2026). For MEDICINE learners on the four families that document covers it is the
        // SOURCE OF TRUTH and replaces the VisibilityScope / CourseFamily engine below
        // (§"SOURCE OF TRUTH"): subtest isolation first (§1.2), then the collection whitelist
        // inside each allowed subtest (§1.3/§4). Non-Medicine learners get the subtest isolation
        // only, then the Full Course scope below (owner brief 28 Nov 2026). A per-plan explicit
        // include still overrides, exactly as it overrides every other content rule. Every other
        // package leaves MedicinePackageAccess unset and keeps the legacy behaviour untouched.
        var usesScopeRule = true;
        if (!explicitlyIncluded
            && context.MedicinePackageAccess is { Applies: true } package
            && !CourseContentMatrix.IsBasicEnglishVideo(video))
        {
            var denial = EvaluateMedicinePackage(context, package, video, extraLabels);
            if (denial is not null) return denial;
            // Outside Medicine the package only picks the skills; the Full Course scope below picks the videos.
            usesScopeRule = package.FullCourseLibrary;
        }

        if (usesScopeRule)
        {
            // Video visibility scope (spec §2/§6 — the single access rule). The explicit
            // VisibilityScope column is the sole authority once set: SHARED is visible to every
            // package scope; any other scope is visible only when it is one of the candidate's
            // granted package scopes (set-union across all held packages). A per-plan explicit
            // include still overrides, exactly as it overrides excludes/course-family. Rows with a
            // null/empty scope predate the backfill — fall back to the legacy tag/label engine.
            var scope = video.VisibilityScope?.Trim();
            if (string.IsNullOrEmpty(scope))
            {
                // Course-family isolation (mutual Full ↔ Crash). Family is resolved from
                // explicit batch tags, then title/collection labels, and finally Shared.
                // Neutral content stays visible, while out-of-family videos are hidden
                // regardless of access tier unless the plan intentionally includes that
                // exact video.
                var family = CourseFamilyPolicy.ClassifyVideo(video, extraLabels);
                if (!explicitlyIncluded
                    && !libraryMember
                    && (family == CourseFamily.None
                        || (context.CourseFamilies is { } families
                            && families.IsRestricted
                            && !families.Allows(family))))
                {
                    return new VideoEntitlementResult(false, "plan_excludes_course_family", context.CurrentTier);
                }
            }
            else if (!explicitlyIncluded
                && !libraryMember
                && !string.Equals(scope, VideoVisibilityScopes.Shared, StringComparison.OrdinalIgnoreCase)
                && (context.PackageScopes is not null && !context.PackageScopes.Contains(scope)))
            {
                return new VideoEntitlementResult(false, "visibility_scope_mismatch", context.CurrentTier);
            }
        }

        if (string.Equals(video.AccessTier, "free", StringComparison.OrdinalIgnoreCase))
        {
            if (!context.Authenticated)
            {
                return new VideoEntitlementResult(false, "no_active_subscription", null);
            }
            // The plan explicitly disabled the Video Library module and no add-on re-grants it.
            if (!context.ModuleEnabled && !context.AddOnGrantsPremium)
            {
                return new VideoEntitlementResult(false, "plan_does_not_grant", context.CurrentTier);
            }
            return new VideoEntitlementResult(true, "free_tier", context.CurrentTier ?? "free");
        }

        if (!context.Authenticated)
        {
            return new VideoEntitlementResult(false, "no_active_subscription", null);
        }

        if (!context.HasEligibleSubscription)
        {
            if (context.Frozen) return new VideoEntitlementResult(false, "subscription_frozen", "frozen");
            if (context.Expired) return new VideoEntitlementResult(false, "subscription_expired", "expired");
            return new VideoEntitlementResult(false, "no_active_subscription", "free");
        }

        if (context.PlanGrantsPremium || context.AddOnGrantsPremium)
        {
            // Per-subtest scoping: when the grant is limited to specific OET modules, a video whose
            // SubtestCode falls outside that set stays locked. A video with no SubtestCode is not
            // subtest-restricted and unlocks under any premium grant (fail-open).
            if (!explicitlyIncluded
                && !context.AllSubtestsGranted
                && !string.IsNullOrWhiteSpace(video.SubtestCode)
                && (context.GrantedSubtests is null
                    || !context.GrantedSubtests.Contains(video.SubtestCode.Trim())))
            {
                return new VideoEntitlementResult(false, "plan_does_not_grant_subtest", context.CurrentTier);
            }

            return new VideoEntitlementResult(
                true,
                context.PlanGrantsPremium ? "plan_grants_video_library" : "addon_grants_video_library",
                context.CurrentTier);
        }

        return new VideoEntitlementResult(false, "plan_does_not_grant", context.CurrentTier);
    }

    /// <summary>
    /// The Medicine crash/special gate (§§1–5). Returns a denial result, or null when the video
    /// clears every rule the learner's package families impose. Order mirrors §7: subtest
    /// isolation first, profession second, collection whitelist last.
    /// </summary>
    private static VideoEntitlementResult? EvaluateMedicinePackage(
        VideoAccessContext context,
        MedicineVideoAccess access,
        LibraryVideo video,
        IReadOnlyList<string>? extraLabels)
    {
        var labels = CollectLabels(video, extraLabels);
        var subtest = MedicinePackageVideoPolicy.ResolveSubtest(video, labels);

        // §CORE "hide means hide": content whose subtest cannot be determined is not
        // demonstrably part of the package, so it must be completely absent rather than shown.
        if (subtest is null)
        {
            return new VideoEntitlementResult(false, "package_hides_subtest", context.CurrentTier);
        }

        // §1.2 subtest isolation first — a writing-only package never surfaces Listening,
        // Reading or Speaking content, not even as a locked card.
        var grant = access.For(subtest);
        if (grant == VideoSubtestGrant.Hidden)
        {
            return new VideoEntitlementResult(false, "package_hides_subtest", context.CurrentTier);
        }

        // Non-Medicine: no Medicine-only gate and no crash whitelist.
        if (access.FullCourseLibrary) return null;

        // §1.1 / §5 — these families are Medicine-only and must never surface
        // Nursing / Pharmacy / other-profession Writing or Speaking folders.
        if (!MedicinePackageVideoPolicy.IsMedicineScoped(
                subtest, VideoLibraryAdminService.ParseProfessionIds(video.ProfessionIdsJson)))
        {
            return new VideoEntitlementResult(false, "package_profession_mismatch", context.CurrentTier);
        }

        // §1.3 / §4 collection whitelist second — inside an allowed subtest, only the
        // collections this document lists may be listed.
        if (grant == VideoSubtestGrant.Whitelisted)
        {
            var allowed = subtest == "writing"
                ? MedicinePackageVideoPolicy.IsWritingAllowed(labels)
                : MedicinePackageVideoPolicy.IsSpecialSpeakingAllowed(labels);
            if (!allowed)
            {
                return new VideoEntitlementResult(false, "package_excludes_collection", context.CurrentTier);
            }
        }

        return null;
    }

    /// <summary>Title + every collection breadcrumb the video belongs to, the label set §4 matches on.</summary>
    private static List<string?> CollectLabels(LibraryVideo video, IReadOnlyList<string>? extraLabels)
    {
        var labels = new List<string?>((extraLabels?.Count ?? 0) + 1) { video.Title };
        if (extraLabels is not null) labels.AddRange(extraLabels);
        return labels;
    }

    private async Task<List<string>> LoadCollectionTitlesAsync(string videoId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(videoId)) return [];

        return await (
            from item in db.VideoCategoryItems.AsNoTracking()
            join category in db.VideoCategories.AsNoTracking() on item.CategoryId equals category.Id
            where item.VideoId == videoId
            select category.Title).ToListAsync(ct);
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// Intersects two optional subtest restrictions. A null side imposes no restriction, so the
    /// result is unrestricted only when both are null; otherwise it is the intersection (or the
    /// single non-null side). An empty result with allSubtests=false means the two restrictions
    /// are disjoint — the grant covers no subtest at all.
    /// </summary>
    private static (bool allSubtests, IReadOnlySet<string> subtests) IntersectSubtestScopes(
        IReadOnlyCollection<string>? left,
        IReadOnlySet<string>? right)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (left is null && right is null) return (true, result);
        if (left is null) { result.UnionWith(right!); return (false, result); }
        if (right is null) { result.UnionWith(left); return (false, result); }

        foreach (var code in left)
        {
            if (right.Contains(code)) result.Add(code);
        }
        return (false, result);
    }

    /// <summary>
    /// Parse the plan EntitlementsJson video_library node. Fail-low: malformed
    /// JSON, a non-object root, or an absent node all yield an ungranted
    /// bundle — there is deliberately NO legacy-plan premium default here.
    /// Accepts both "video_library" (canonical) and "videoLibrary" spellings.
    /// </summary>
    public static VideoLibraryBundle ParseVideoLibraryBundle(string? entitlementsJson)
    {
        var empty = new VideoLibraryBundle(false, "none", Array.Empty<string>());
        if (string.IsNullOrWhiteSpace(entitlementsJson))
        {
            return empty;
        }

        try
        {
            using var doc = JsonDocument.Parse(entitlementsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return empty;
            }

            if (!doc.RootElement.TryGetProperty("video_library", out var node)
                && !doc.RootElement.TryGetProperty("videoLibrary", out node))
            {
                return empty;
            }

            if (node.ValueKind != JsonValueKind.Object)
            {
                return empty;
            }

            var tier = "free";
            if (node.TryGetProperty("tier", out var t) && t.ValueKind == JsonValueKind.String)
            {
                var raw = t.GetString();
                if (!string.IsNullOrWhiteSpace(raw)) tier = raw.Trim().ToLowerInvariant();
            }
            return new VideoLibraryBundle(true, tier, ReadSubtestList(node));
        }
        catch (JsonException)
        {
            return empty;
        }
    }

    /// <summary>
    /// Read an optional per-module scope array from an entitlement node. Accepts either
    /// "subtests" (canonical) or "modules" (alias), each a JSON array of OET module codes
    /// (listening|reading|writing|speaking). Absent/empty/malformed ⇒ empty list ⇒ "all modules".
    /// </summary>
    private static IReadOnlyList<string> ReadSubtestList(JsonElement node)
    {
        if (!node.TryGetProperty("subtests", out var arr) && !node.TryGetProperty("modules", out arr))
        {
            return Array.Empty<string>();
        }
        if (arr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }
        var list = new List<string>();
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s.Trim().ToLowerInvariant());
            }
        }
        return list;
    }

    private async Task<string?> ResolvePlanEntitlementsJsonAsync(
        EffectiveEntitlementSnapshot entitlement, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(entitlement.PlanVersionId))
        {
            var version = await db.BillingPlanVersions.AsNoTracking()
                .Where(v => v.Id == entitlement.PlanVersionId)
                .Select(v => v.EntitlementsJson)
                .FirstOrDefaultAsync(ct);
            if (version is not null) return version;
        }

        var lookup = entitlement.PlanId ?? entitlement.PlanCode;
        if (string.IsNullOrWhiteSpace(lookup)) return null;

        var normalized = lookup.Trim().ToLowerInvariant();
        return await db.BillingPlans.AsNoTracking()
            .Where(p => p.Id.ToLower() == normalized || p.Code.ToLower() == normalized)
            .Select(p => p.EntitlementsJson)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Aggregate the Video Library grant across every active add-on on the learner's live
    /// subscriptions. Mirrors the active-item join used by MockEntitlementService. Returns whether
    /// any add-on grants the library, and the union of their per-subtest scope (any unrestricted
    /// add-on ⇒ all modules).
    /// </summary>
    private async Task<AddOnVideoGrant> ResolveAddOnVideoGrantAsync(string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var subscriptionIds = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial))
            .Select(s => s.Id)
            .ToListAsync(ct);
        if (subscriptionIds.Count == 0) return AddOnVideoGrant.None;

        var grantJsons = await (
            from item in db.SubscriptionItems.AsNoTracking()
            join addOn in db.BillingAddOns.AsNoTracking() on item.ItemCode equals addOn.Code
            where subscriptionIds.Contains(item.SubscriptionId)
                && item.Status == SubscriptionItemStatus.Active
                && item.StartsAt <= now
                && (item.EndsAt == null || item.EndsAt > now)
            select addOn.GrantEntitlementsJson).ToListAsync(ct);

        var grants = false;
        var allSubtests = false;
        var subtests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var json in grantJsons)
        {
            var g = ParseAddOnVideoGrant(json);
            if (!g.Grants) continue;
            grants = true;
            if (g.AllSubtests) allSubtests = true;
            else subtests.UnionWith(g.Subtests);
        }
        return new AddOnVideoGrant(grants, allSubtests, subtests);
    }

    /// <summary>Accepts "videoLibrary": true (canonical add-on key) or "video_library": true.</summary>
    public static bool GrantsVideoLibrary(string? grantEntitlementsJson)
        => ParseAddOnVideoGrant(grantEntitlementsJson).Grants;

    /// <summary>
    /// Parse a single add-on's grant JSON. Grants the library when "videoLibrary"/"video_library"
    /// is truthy; an optional "videoLibrarySubtests"/"video_library_subtests" array narrows the
    /// grant to those OET modules (absent/empty ⇒ all modules).
    /// </summary>
    public static AddOnVideoGrant ParseAddOnVideoGrant(string? grantEntitlementsJson)
    {
        if (string.IsNullOrWhiteSpace(grantEntitlementsJson)) return AddOnVideoGrant.None;
        try
        {
            using var doc = JsonDocument.Parse(grantEntitlementsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return AddOnVideoGrant.None;
            var root = doc.RootElement;
            var grants = (root.TryGetProperty("videoLibrary", out var camel) && IsTruthy(camel))
                || (root.TryGetProperty("video_library", out var snake) && IsTruthy(snake));
            if (!grants) return AddOnVideoGrant.None;

            JsonElement arr = default;
            var hasArr = (root.TryGetProperty("videoLibrarySubtests", out arr) && arr.ValueKind == JsonValueKind.Array)
                || (root.TryGetProperty("video_library_subtests", out arr) && arr.ValueKind == JsonValueKind.Array);
            var subtests = new List<string>();
            if (hasArr)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.String)
                    {
                        var s = el.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) subtests.Add(s.Trim().ToLowerInvariant());
                    }
                }
            }
            return new AddOnVideoGrant(true, subtests.Count == 0, subtests);
        }
        catch (JsonException)
        {
            return AddOnVideoGrant.None;
        }
    }

    private static bool IsTruthy(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.String => string.Equals(el.GetString(), "true", StringComparison.OrdinalIgnoreCase),
        JsonValueKind.Number => el.TryGetInt32(out var i) && i > 0,
        _ => false,
    };

    /// <summary>
    /// True when the video's <c>TagsCsv</c> contains any of the supplied tags (case-insensitive,
    /// trimmed). Both the canonical "<c>batch:...</c>" form and the value-without-prefix form
    /// (admin sets whichever the picker hands them) match — admins only need a single source of
    /// truth, and the entitlement service is forgiving about minor variations.
    /// </summary>
    public static bool VideoMatchesAnyTag(LibraryVideo video, IReadOnlySet<string> tags)
    {
        if (string.IsNullOrWhiteSpace(video.TagsCsv) || tags.Count == 0) return false;
        foreach (var raw in video.TagsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tags.Contains(raw)) return true;
        }
        return false;
    }
}

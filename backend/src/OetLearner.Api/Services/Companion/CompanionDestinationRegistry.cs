using System.Collections.Concurrent;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// What kind of place a destination is. Used to bias search and to let the
/// companion phrase the suggestion correctly ("open", "practise", "upgrade").
/// </summary>
public enum CompanionDestinationKind
{
    Practice,
    Learning,
    Progress,
    Library,
    Account,
    Commerce,
    Support,
}

/// <summary>
/// One learner-reachable place in the product — the SAMI query bank's
/// <c>resource_id</c> row (section 4).
///
/// <para>
/// This registry is the <b>only</b> vocabulary the companion has for navigation.
/// The model never emits a URL; it emits an <see cref="Id"/> from this table and
/// the server builds the link (F-023, and the hard rule behind F-098…F-101).
/// A hallucinated id resolves to "unknown destination" instead of a broken or —
/// worse — a plausible-looking wrong link.
/// </para>
/// </summary>
public sealed record CompanionDestination
{
    /// <summary>Verification stamp carried by every catalog row (route-tree audit).</summary>
    public const string VerifiedOn = "2026-10-13";

    /// <summary>What the stamp was checked against.</summary>
    public const string VerifiedAgainst = "learner route tree (app/**) at main d0931ac1d";

    /// <summary>Stable id the model cites. Never renamed; retire instead.</summary>
    public required string Id { get; init; }

    public required string Title { get; init; }

    /// <summary>
    /// Web-relative path. Resolved through <c>PlatformLinkService</c>. Empty for an
    /// <see cref="Unmapped"/> resource. May contain <c>{planCode}</c>, replaced with
    /// the learner's own package code at resolution time.
    /// </summary>
    public required string Path { get; init; }

    public required CompanionDestinationKind Kind { get; init; }

    /// <summary>One line the model may quote when suggesting this place.</summary>
    public required string Description { get; init; }

    /// <summary>OET subtest this belongs to, when it is subtest-specific.</summary>
    public string? SubtestCode { get; init; }

    /// <summary>Subscription module key checked with <c>IsModuleEnabled</c>.</summary>
    public string? RequiredModuleKey { get; init; }

    /// <summary>Platform feature flag that must be on for the surface to exist.</summary>
    public string? RequiredFeatureFlag { get; init; }

    /// <summary>Null means every profession.</summary>
    public IReadOnlyList<ExamProfession>? Professions { get; init; }

    /// <summary>
    /// Set when this id is kept only so old references still resolve. Resolution
    /// follows the pointer and returns the canonical destination, so a retired id
    /// never produces a dead end.
    /// </summary>
    public string? SupersededById { get; init; }

    /// <summary>
    /// True for surfaces that put the learner straight into a timed or immersive
    /// activity — an exam runner, a practice player, a mock. The resolution
    /// carries it through as a <i>confirmation</i> requirement: the answer says
    /// what is about to start and the learner presses the button.
    /// </summary>
    public bool Immersive { get; init; }

    /// <summary>
    /// Gated on <c>TutorBookUnlocked</c> rather than on a module key. The Tutor
    /// Book is sold as an add-on and unlocks a subscription flag; it is not one of
    /// the admin-togglable dashboard modules.
    /// </summary>
    public bool RequiresTutorBook { get; init; }

    /// <summary>
    /// The learner needs a live (eligible, unfrozen) package. <c>IsModuleEnabled</c>
    /// fails open for a learner with no explicit module list, so on its own it
    /// would let a never-subscribed learner "have" the Materials or Video library.
    /// </summary>
    public bool RequiresEligibleSubscription { get; init; }

    /// <summary>
    /// Gated on the Basic English bundle flag OR the module, minus a per-user
    /// deny. <c>IsModuleEnabled(BasicEnglish)</c> alone reads false for a learner
    /// whose bundle flag is set but whose module list is explicit.
    /// </summary>
    public bool RequiresBasicEnglish { get; init; }

    /// <summary>
    /// The resource is known to exist in the product description but has no
    /// verified route in the current build (for example separate Reading, Writing
    /// and Speaking Recalls pages). It is never linked; the answer says so. An
    /// admin mapping can supply a route later without a deploy.
    /// </summary>
    public bool Unmapped { get; init; }

    /// <summary>Verified places to suggest instead, when this one cannot be opened.</summary>
    public IReadOnlyList<string> FallbackIds { get; init; } = Array.Empty<string>();

    /// <summary>Admin / content owner responsible for correcting the mapping.</summary>
    public string Owner { get; init; } = "Platform content owner";

    /// <summary>The API, table or config that owns the value (query bank section 4).</summary>
    public string SourceOfTruth { get; init; } = "Learner route tree (app/**) + live entitlement snapshot";

    /// <summary>Extra search terms; the title and description are always searched.</summary>
    public string Keywords { get; init; } = string.Empty;
}

/// <summary>
/// The outcome of resolving a destination for one learner. Either an absolute
/// URL, or a refusal carrying enough for the companion to explain itself and
/// offer the upgrade path — never a URL the learner cannot use.
/// </summary>
public sealed record CompanionDestinationResolution(
    bool Allowed,
    string Id,
    string Title,
    string? Url,
    string Reason,
    CompanionDestinationKind Kind = CompanionDestinationKind.Learning,
    string? RequiredScope = null,
    /// <summary>
    /// True for a timed or immersive surface. The companion must say what is
    /// about to start and get agreement before opening it.
    /// </summary>
    bool RequiresConfirmation = false,
    /// <summary>The web-relative route that was linked (never a model-produced value).</summary>
    string? Path = null,
    /// <summary>The resource exists but has no verified route in this build.</summary>
    bool Unmapped = false,
    /// <summary>The description line from the registry, for answer templates.</summary>
    string? Description = null)
{
    public static CompanionDestinationResolution Unknown(string id) =>
        new(false, id, id, null, "unknown_destination");
}

public interface ICompanionDestinationRegistry
{
    /// <summary>Every destination in the catalog, entitlement not applied.</summary>
    IReadOnlyList<CompanionDestination> All { get; }

    /// <summary>Resolves one id to a server-built URL, re-checking entitlement.</summary>
    Task<CompanionDestinationResolution> ResolveAsync(
        string destinationId,
        CompanionTurnContext context,
        CancellationToken ct);

    /// <summary>
    /// Destinations this learner can actually open, ranked against a free-text
    /// query. Locked ones are excluded, so the companion cannot advertise a
    /// place and then fail to open it. English, Arabic and mixed queries are
    /// matched on language-neutral concepts (<see cref="SamiText"/>).
    /// </summary>
    Task<IReadOnlyList<CompanionDestinationResolution>> SearchAsync(
        string? query,
        CompanionTurnContext context,
        int limit,
        CancellationToken ct);
}

/// <summary>
/// Serves F-023 and unblocks F-098…F-101; since the SAMI query bank (13 Oct 2026)
/// it is also the canonical <i>resource registry</i> behind the 200-intent
/// matcher, so every location answer resolves here and nowhere else.
///
/// <para><b>Why a static table.</b> The alternative — letting the model compose
/// a path — fails in two ways that matter commercially: it can invent a route
/// that 404s, and it can link straight past a paywall. A closed vocabulary makes
/// both impossible, and makes every navigation suggestion auditable.</para>
///
/// <para><b>Entitlement is re-checked at resolve time</b>, from the entitlement
/// snapshot rather than from the turn context's flattened scope list, because
/// module access has fail-open/deny-override semantics that only
/// <see cref="EffectiveEntitlementSnapshot.IsModuleEnabled"/> gets right.</para>
///
/// <para><b>Admin corrections.</b> A route can be corrected by an admin mapping
/// (<see cref="ISamiMappingOverrides"/>) without a deploy or a prompt change; the
/// override replaces the catalog path and is still entitlement-gated. When the
/// web build's route manifest is known and the path is not in it, the link is
/// withheld ("route_unverified") rather than sent to a 404.</para>
/// </summary>
public sealed class CompanionDestinationRegistry(
    IEffectiveEntitlementResolver entitlements,
    ICompanionFeatureFlags flags,
    PlatformLinkService links,
    ISamiMappingOverrides? mappings = null,
    ISamiRouteManifest? manifest = null) : ICompanionDestinationRegistry
{
    public IReadOnlyList<CompanionDestination> All => Catalog;

    /// <summary>
    /// The catalog as static data, for <see cref="CompanionPlatformMapIndexer"/>.
    /// Indexing happens outside a request, so it has no registry instance and no
    /// learner to resolve entitlement against — it publishes what the product
    /// contains, and opening any of it still goes through <see cref="ResolveAsync"/>.
    /// </summary>
    internal static IReadOnlyList<CompanionDestination> CatalogForIndexing => Catalog;

    /// <summary>Static lookup (following one supersede pointer); null when unknown.</summary>
    public static CompanionDestination? FindStatic(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var found = Find(id.Trim());
        if (found is { SupersededById: { } canonicalId }) return Find(canonicalId);
        return found;
    }

    public async Task<CompanionDestinationResolution> ResolveAsync(
        string destinationId,
        CompanionTurnContext context,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(destinationId)) return CompanionDestinationResolution.Unknown("");

        var id = destinationId.Trim();
        var destination = Find(id);
        if (destination is null) return CompanionDestinationResolution.Unknown(id);

        // Follow at most one redirect. Retired ids point at live ones; a chain
        // would be a catalog authoring error, and silently walking it would hide it.
        if (destination.SupersededById is { } canonicalId)
        {
            var canonical = Find(canonicalId);
            if (canonical is null) return CompanionDestinationResolution.Unknown(id);
            destination = canonical;
        }

        var snapshot = await entitlements.ResolveAsync(context.UserId, ct);
        return await EvaluateAsync(destination, context, snapshot, ct);
    }

    public async Task<IReadOnlyList<CompanionDestinationResolution>> SearchAsync(
        string? query,
        CompanionTurnContext context,
        int limit,
        CancellationToken ct)
    {
        var snapshot = await entitlements.ResolveAsync(context.UserId, ct);
        var terms = Tokenise(query);
        var concepts = QueryConcepts(query);
        var hasQuery = terms.Count > 0 || concepts.Count > 0;

        var scored = new List<(CompanionDestination Destination, int Score)>();
        foreach (var destination in Catalog)
        {
            if (destination.SupersededById is not null) continue; // never surface an alias
            if (destination.Unmapped && !await HasRouteOverrideAsync(destination.Id, ct)) continue;
            var score = Score(destination, terms, concepts, context);
            if (hasQuery && score == 0) continue;
            scored.Add((destination, score));
        }

        var results = new List<CompanionDestinationResolution>();
        foreach (var (destination, _) in scored.OrderByDescending(x => x.Score).ThenBy(x => x.Destination.Title))
        {
            if (results.Count >= Math.Clamp(limit, 1, 25)) break;
            var resolution = await EvaluateAsync(destination, context, snapshot, ct);
            if (!resolution.Allowed) continue; // do not advertise what cannot be opened
            results.Add(resolution);
        }

        return results;
    }

    private async Task<bool> HasRouteOverrideAsync(string id, CancellationToken ct)
    {
        if (mappings is null) return false;
        return !string.IsNullOrWhiteSpace(await mappings.GetRouteOverrideAsync(id, ct));
    }

    private async Task<CompanionDestinationResolution> EvaluateAsync(
        CompanionDestination destination,
        CompanionTurnContext context,
        EffectiveEntitlementSnapshot snapshot,
        CancellationToken ct)
    {
        // A resource with no verified route is "cannot be verified" for EVERYONE, whatever
        // their package: telling a learner it "isn't in their package" would assert a page
        // that does not exist.
        if (destination.Unmapped
            && string.IsNullOrWhiteSpace(await EffectivePathAsync(destination, snapshot, ct)))
        {
            return new CompanionDestinationResolution(
                false, destination.Id, destination.Title, null, "route_unverified", destination.Kind,
                Unmapped: true, Description: destination.Description);
        }

        // The platform flag is the only check that needs to go to the database,
        // so it is asked first and the rest is decided by Gate, which is pure.
        if (destination.RequiredFeatureFlag is { } flagKey
            && !await flags.IsPlatformFlagOnAsync(flagKey, ct))
        {
            return new CompanionDestinationResolution(
                false, destination.Id, destination.Title, null, "surface_disabled", destination.Kind,
                Description: destination.Description);
        }

        var gated = Gate(destination, context, snapshot);
        if (!gated.Allowed) return gated;

        var path = await EffectivePathAsync(destination, snapshot, ct);
        if (string.IsNullOrWhiteSpace(path))
        {
            // Known resource, no verified route in this build. Never guess one.
            return new CompanionDestinationResolution(
                false, destination.Id, destination.Title, null, "route_unverified", destination.Kind,
                Unmapped: true, Description: destination.Description);
        }

        if (manifest is not null && await manifest.IsKnownRouteAsync(path, ct) == false)
        {
            // The deployed web build positively does not contain this page.
            return new CompanionDestinationResolution(
                false, destination.Id, destination.Title, null, "route_unverified", destination.Kind,
                Path: path, Description: destination.Description);
        }

        return gated with { Url = links.BuildWebUrl(path), Path = path };
    }

    private async Task<string> EffectivePathAsync(
        CompanionDestination destination,
        EffectiveEntitlementSnapshot snapshot,
        CancellationToken ct)
    {
        var path = destination.Path;
        if (mappings is not null)
        {
            var overridden = await mappings.GetRouteOverrideAsync(destination.Id, ct);
            if (!string.IsNullOrWhiteSpace(overridden)) path = overridden!;
        }

        if (path.Contains("{planCode}", StringComparison.Ordinal))
        {
            // The learner's own package page; the subscriptions catalog when none.
            path = string.IsNullOrWhiteSpace(snapshot.PlanCode)
                ? "/subscriptions"
                : path.Replace("{planCode}", Uri.EscapeDataString(snapshot.PlanCode), StringComparison.Ordinal);
        }

        return path;
    }

    /// <summary>
    /// Every entitlement decision for one destination, as a pure function.
    ///
    /// <para>
    /// Separated from <see cref="EvaluateAsync"/> so the rules can be exercised
    /// against a hand-built entitlement snapshot (the Sami self-check does exactly
    /// that) rather than against a database seeded with subscriptions. These are
    /// the checks that decide whether a paying learner gets in and a lapsed one
    /// does not.
    /// </para>
    ///
    /// <para>The URL is filled in by the caller, so this can never hand one back
    /// by accident on a refusal path.</para>
    /// </summary>
    internal static CompanionDestinationResolution Gate(
        CompanionDestination destination,
        CompanionTurnContext context,
        EffectiveEntitlementSnapshot snapshot)
    {
        CompanionDestinationResolution Refuse(string reason, string? scope = null) =>
            new(false, destination.Id, destination.Title, null, reason, destination.Kind, scope,
                Unmapped: destination.Unmapped, Description: destination.Description);

        if (destination.Professions is { Count: > 0 } professions)
        {
            // No valid profession on file: ask for it instead of testing the Medicine placeholder.
            if (!context.ProfessionConfirmed) return Refuse("profession_required");
            if (!professions.Contains(context.Profession)) return Refuse("wrong_profession");
        }

        // Expiry, checked before the module gate.
        //
        // An expired course leaves ExpiresAt in the past while the module list
        // can still read as enabled, so an expired learner resolved every gated
        // destination and was handed a working link into content they no longer
        // have. Anything needing a package therefore has to ask whether the
        // package is still live, and the answer leads to renewal rather than to
        // a locked page.
        //
        // The Tutor Book is deliberately NOT in this list: snapshot.ExpiresAt is
        // the course expiry, and a learner can hold a live Tutor Book on an
        // expired course. TutorBookUnlocked is the authority for it.
        var needsLiveAccess = destination.RequiredModuleKey is not null
            || destination.RequiresEligibleSubscription
            || destination.RequiresBasicEnglish;
        if (needsLiveAccess && snapshot.ExpiresAt is { } expiresAt && expiresAt <= DateTimeOffset.UtcNow)
        {
            return Refuse("access_expired", "renew");
        }

        if (destination.RequiresTutorBook && !snapshot.TutorBookUnlocked)
        {
            return Refuse("module_not_entitled", "tutor-book");
        }

        if (destination.RequiresEligibleSubscription
            && (!snapshot.HasEligibleSubscription || snapshot.IsFrozen))
        {
            return Refuse("module_not_entitled", "package");
        }

        if (destination.RequiresBasicEnglish)
        {
            var enabled = snapshot.BasicEnglishUnlocked
                || snapshot.EnabledModules.Contains(ModuleKeys.BasicEnglish, StringComparer.OrdinalIgnoreCase);
            var denied = snapshot.DisabledModules.Contains(ModuleKeys.BasicEnglish, StringComparer.OrdinalIgnoreCase);
            if (!enabled || denied) return Refuse("module_not_entitled", $"module:{ModuleKeys.BasicEnglish}");
        }

        if (destination.RequiredModuleKey is { } moduleKey && !snapshot.IsModuleEnabled(moduleKey))
        {
            return Refuse("module_not_entitled", $"module:{moduleKey}");
        }

        // Never hand back a link into a timed activity while the learner is
        // already inside a protected attempt. Starting a second one mid-exam is
        // the kind of "helpful" action that costs somebody their attempt.
        if (destination.Immersive && context.ExamMode)
        {
            return Refuse("exam_in_progress");
        }

        return new CompanionDestinationResolution(
            true, destination.Id, destination.Title, null, "allowed",
            destination.Kind, RequiredScope: null, RequiresConfirmation: destination.Immersive,
            Unmapped: destination.Unmapped, Description: destination.Description);
    }

    private static CompanionDestination? Find(string id) =>
        Catalog.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));

    private static List<string> Tokenise(string? query) =>
        string.IsNullOrWhiteSpace(query)
            ? []
            : query.ToLowerInvariant()
                .Split([' ', ',', '.', '?', '!', '/', '-', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length > 2)
                .Distinct()
                .ToList();

    // Concepts that describe the question rather than the place. They would make
    // every destination "match", so they never contribute to a score.
    private static readonly HashSet<string> CueConcepts = new(StringComparer.Ordinal)
    {
        "nav", "how", "what", "why", "when", "who", "not", "have", "see", "now", "start", "continue",
        "next", "back", "include", "access", "denied", "today", "tomorrow", "day", "week", "month",
    };

    private static List<string> QueryConcepts(string? query) =>
        SamiText.Concepts(query).Where(c => !CueConcepts.Contains(c)).Distinct().ToList();

    private static readonly ConcurrentDictionary<string, HashSet<string>> DestinationConcepts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The language-neutral concept bag of a destination (title, description, keywords).</summary>
    internal static HashSet<string> ConceptsOf(CompanionDestination destination) =>
        DestinationConcepts.GetOrAdd(destination.Id, _ =>
        {
            var text = $"{destination.Id.Replace('.', ' ')} {destination.Title} {destination.Description} {destination.Keywords}";
            return new HashSet<string>(SamiText.Concepts(text), StringComparer.Ordinal);
        });

    private static int Score(
        CompanionDestination destination,
        List<string> terms,
        List<string> concepts,
        CompanionTurnContext context)
    {
        var score = 0;

        // A destination for the subtest the learner is currently looking at is
        // almost always the right one, so the surface hint is worth real weight.
        if (destination.SubtestCode is not null
            && string.Equals(destination.SubtestCode, context.Envelope.SubtestCode, StringComparison.OrdinalIgnoreCase))
        {
            score += 5;
        }

        if (terms.Count == 0 && concepts.Count == 0) return score;

        var haystack = $"{destination.Id} {destination.Title} {destination.Description} {destination.Keywords}"
            .ToLowerInvariant();

        foreach (var term in terms)
        {
            if (haystack.Contains(term, StringComparison.Ordinal)) score += 3;
        }

        var destinationConcepts = ConceptsOf(destination);
        foreach (var concept in concepts)
        {
            if (destinationConcepts.Contains(concept)) score += 3;
        }

        return score;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // The catalog. Every path here was checked against the learner route tree
    // (app/**) on 2026-10-13; redirect-only routes are deliberately absent.
    //
    // Immersive players and exam runners are present and marked Immersive, which
    // turns the old exclusion into a confirmation step: the companion says what
    // is about to start and the learner presses the button.
    // ─────────────────────────────────────────────────────────────────────────
    private static readonly IReadOnlyList<CompanionDestination> Catalog =
    [
        // ── Practice and exams ────────────────────────────────────────────────
        new() { Id = "writing.practice", Title = "Writing practice", Path = "/writing", Kind = CompanionDestinationKind.Practice, SubtestCode = "writing", Description = "The Writing hub: write referral letters and get a detailed assessment against the Writing rulebook.", Keywords = "letter referral discharge transfer task" },
        new() { Id = "speaking.practice", Title = "Speaking practice", Path = "/speaking", Kind = CompanionDestinationKind.Practice, SubtestCode = "speaking", Description = "The Speaking hub: role-play cards with feedback on the speaking criteria.", Keywords = "role play roleplay card interlocutor" },
        // The one-to-one private Speaking booking page (learner route app/(learner)/private-speaking). It is a purchase-and-booking surface open to any signed-in learner, so it carries no module or subscription gate.
        new() { Id = "private.speaking", Title = "Private Speaking sessions", Path = "/private-speaking", Kind = CompanionDestinationKind.Commerce, SubtestCode = "speaking", SourceOfTruth = "app/(learner)/private-speaking/page.tsx", Description = "Book a one-to-one private Speaking session with a tutor and manage your bookings.", Keywords = "private one to one tutor booking appointment book session lesson" },
        new() { Id = "reading.practice", Title = "Reading practice", Path = "/reading", Kind = CompanionDestinationKind.Practice, SubtestCode = "reading", Description = "The Reading hub: timed papers and part A, B and C practice.", Keywords = "part matching gap fill text" },
        new() { Id = "listening.practice", Title = "Listening practice", Path = "/listening", Kind = CompanionDestinationKind.Practice, SubtestCode = "listening", Description = "The Listening hub: papers, drills and lessons.", Keywords = "audio consultation extract drill" },
        new() { Id = "pronunciation.practice", Title = "Pronunciation practice", Path = "/pronunciation", Kind = CompanionDestinationKind.Practice, SubtestCode = "speaking", Description = "Pronunciation drills and minimal-pair discrimination.", Keywords = "accent intonation stress sounds" },
        new() { Id = "grammar.practice", Title = "Grammar", Path = "/grammar", Kind = CompanionDestinationKind.Practice, Description = "Grammar lessons, topics and exercises.", Keywords = "tense article preposition clause material" },
        new() { Id = "conversation.practice", Title = "AI conversation", Path = "/conversation", Kind = CompanionDestinationKind.Practice, SubtestCode = "speaking", Description = "Live spoken practice with the AI conversation partner.", Keywords = "voice talk speak partner" },
        new() { Id = "practice.hub", Title = "Practice", Path = "/practice", Kind = CompanionDestinationKind.Practice, Description = "Choose a practice mode: practice exams, interleaved practice and quick sessions.", Keywords = "practice exams papers drill quick session interleaved" },
        new() { Id = "mock.exams", Title = "Mock exams", Path = "/mocks", Kind = CompanionDestinationKind.Practice, Description = "The mock exam hub: full-length timed mocks by subtest. Mocks are separate purchases (the Full Mock packages).", Keywords = "full test simulation timed" },

        // Immersive surfaces. Marked Immersive so a timed paper is never opened
        // without the learner pressing the button.
        new() { Id = "writing.start", Title = "Start a writing task", Path = "/writing/practice/library", Kind = CompanionDestinationKind.Practice, SubtestCode = "writing", Immersive = true, Description = "Pick a Writing task from the library and submit a letter for assessment.", Keywords = "start begin write letter task now practice submit assessment" },
        new() { Id = "speaking.start", Title = "Start a speaking card", Path = "/speaking/selection", Kind = CompanionDestinationKind.Practice, SubtestCode = "speaking", Immersive = true, Description = "Pick a Speaking role-play card from the practice library and start the assessed practice.", Keywords = "start begin speak card role play now practice assessment" },
        new() { Id = "reading.start", Title = "Start a reading paper", Path = "/reading/exam", Kind = CompanionDestinationKind.Practice, SubtestCode = "reading", Immersive = true, Description = "Begin a full Reading exam paper now. It is timed.", Keywords = "start begin reading paper now timed exam mock" },
        new() { Id = "listening.start", Title = "Start a listening paper", Path = "/listening/exam", Kind = CompanionDestinationKind.Practice, SubtestCode = "listening", Immersive = true, Description = "Begin a full Listening exam paper now. It is timed.", Keywords = "start begin listening paper now timed exam mock" },
        new() { Id = "mock.start", Title = "Start a mock exam", Path = "/mocks/setup", Kind = CompanionDestinationKind.Practice, Immersive = true, Description = "Choose a published mock bundle and begin a full timed mock exam under test conditions.", Keywords = "start begin mock full exam timed simulation" },
        new() { Id = "mock.start.listening", Title = "Start a Listening mock", Path = "/mocks/setup?subtest=listening", Kind = CompanionDestinationKind.Practice, SubtestCode = "listening", Immersive = true, Description = "Set up and start a Listening mock exam.", Keywords = "start begin listening mock timed" },
        new() { Id = "mock.start.reading", Title = "Start a Reading mock", Path = "/mocks/setup?subtest=reading", Kind = CompanionDestinationKind.Practice, SubtestCode = "reading", Immersive = true, Description = "Set up and start a Reading mock exam.", Keywords = "start begin reading mock timed" },

        new() { Id = "listening.dictation", Title = "Listening dictation", Path = "/listening/dictation", Kind = CompanionDestinationKind.Practice, SubtestCode = "listening", Description = "Dictation drills for Part A note completion, numbers and spelling.", Keywords = "dictation spelling note completion type numbers dates" },
        new() { Id = "reading.drills", Title = "Reading practice hub", Path = "/reading/practice", Kind = CompanionDestinationKind.Practice, SubtestCode = "reading", Description = "Untimed Reading practice, one part (A, B or C) at a time.", Keywords = "drill part a b c skim scan practice untimed" },

        // ── Recalls (the vocabulary Recalls module) ──────────────────────────
        // The standalone "Listening Recalls" product (plan code listening-recalls) is
        // tap-to-listen vocabulary drills, delivered through the Recalls module. Its
        // learner surface is /recalls/words. An earlier catalog pointed this id at
        // /listening/practice, a route that does not exist and a different product.
        new() { Id = "listening.recalls", Title = "Listening Recalls", Path = "/recalls/words", Kind = CompanionDestinationKind.Learning, SubtestCode = "listening", RequiredModuleKey = ModuleKeys.Recalls, RequiresEligibleSubscription = true, SourceOfTruth = "Recalls module (PlanModulePolicy) + /recalls/words page", FallbackIds = ["tutor.book.audio", "listening.dictation"], Description = "Tap-to-listen vocabulary drills: recall words with British accent audio, repeat them, practise spelling and save favourites.", Keywords = "recall recalls listening words vocabulary audio spelling tap listen favourites standalone" },
        new() { Id = "vocabulary.recalls", Title = "Recalls home", Path = "/recalls", Kind = CompanionDestinationKind.Learning, RequiredModuleKey = ModuleKeys.Recalls, RequiresEligibleSubscription = true, Description = "The Recalls hub: vocabulary banks, flashcards, today's due words and saved words.", Keywords = "recalls words terms lexis flashcard hub home" },
        new() { Id = "vocabulary.favourites", Title = "Saved words", Path = "/recalls/favourites", Kind = CompanionDestinationKind.Learning, RequiredModuleKey = ModuleKeys.Recalls, RequiresEligibleSubscription = true, Description = "Words the learner has bookmarked to revisit.", Keywords = "saved bookmark favourite starred words" },
        new() { Id = "vocabulary", Title = "Vocabulary banks", Path = "/recalls/words", Kind = CompanionDestinationKind.Learning, RequiredModuleKey = ModuleKeys.Recalls, RequiresEligibleSubscription = true, Description = "Browse medical vocabulary, flashcards, type-to-spell and quizzes.", Keywords = "word term definition flashcard quiz browse lexis vocabulary material" },
        new() { Id = "review.queue", Title = "Review queue", Path = "/recalls/words", Kind = CompanionDestinationKind.Learning, RequiredModuleKey = ModuleKeys.Recalls, RequiresEligibleSubscription = true, Description = "Spaced-repetition review of the words due today.", Keywords = "spaced repetition due revise review" },

        // Owner decision (13 Oct 2026): the website has no Recalls page except Listening
        // (the Recalls module above, /recalls/words). The Reading, Writing and Speaking
        // recalls are inside the Tutor Book of Recalls, which candidates purchase. So these
        // three resolve to the Tutor Book reader for a learner who owns it, and to the Tutor
        // Book purchase page (tutor.book.purchase) for one who does not. Never a page that
        // does not exist.
        new() { Id = "reading.recalls", Title = "Reading Recalls", Path = "/learner/tutor-book", Kind = CompanionDestinationKind.Library, SubtestCode = "reading", RequiresTutorBook = true, SourceOfTruth = "Owner decision 2026-10-13 + TutorBookUnlocked + /learner/tutor-book", FallbackIds = ["listening.recalls"], Description = "There is no separate Reading Recalls page on the website. The Reading recalls are inside the Tutor Book of Recalls, which candidates can purchase: the recall-based exams, answer rationales and the Reading dictionary.", Keywords = "reading recall recalls tutor book" },
        new() { Id = "writing.recalls", Title = "Writing Recalls", Path = "/learner/tutor-book", Kind = CompanionDestinationKind.Library, SubtestCode = "writing", RequiresTutorBook = true, SourceOfTruth = "Owner decision 2026-10-13 + TutorBookUnlocked + /learner/tutor-book", FallbackIds = ["listening.recalls"], Description = "There is no separate Writing Recalls page on the website. The Writing recalls are inside the Tutor Book of Recalls, which candidates can purchase: the recall-based Writing tasks with model answers.", Keywords = "writing recall recalls tutor book" },
        new() { Id = "speaking.recalls", Title = "Speaking Recalls", Path = "/learner/tutor-book", Kind = CompanionDestinationKind.Library, SubtestCode = "speaking", RequiresTutorBook = true, SourceOfTruth = "Owner decision 2026-10-13 + TutorBookUnlocked + /learner/tutor-book", FallbackIds = ["listening.recalls"], Description = "There is no separate Speaking Recalls page on the website. The Speaking recalls are inside the Tutor Book of Recalls, which candidates can purchase.", Keywords = "speaking recall recalls tutor book" },
        new() { Id = "tutor.book.purchase", Title = "Get the Tutor Book of Recalls", Path = "/subscriptions?package=tutorbook-first-edition-2026", Kind = CompanionDestinationKind.Commerce, SourceOfTruth = "lib/catalog-website-packages.ts (tutor-book) + /subscriptions", Description = "The Tutor Book of Recalls (TutorBook, First Edition 2026): 8 full recall-based exams, model answers, rationales, Listening scripts and the Reading dictionary.", Keywords = "tutor book tutorbook recalls buy purchase get package" },

        // ── Tutor Book ───────────────────────────────────────────────────────
        // TutorBookUnlocked, NOT IsModuleEnabled — the two are different flags and
        // gating on the wrong one either hides the book from someone who bought it
        // or advertises it to someone who did not. The audio scripts, answers and
        // the Reading dictionary are tabs/sections of this one reader.
        new() { Id = "tutor.book", Title = "The Tutor Book", Path = "/learner/tutor-book", Kind = CompanionDestinationKind.Library, RequiresTutorBook = true, SourceOfTruth = "TutorBookUnlocked (subscription flag) + /learner/tutor-book", Description = "The Tutor Book reader, for learners whose package includes it: recall-based exams, model answers, rationales, Listening scripts and the Reading dictionary.", Keywords = "tutor book sessions comprehensive recall exams model answers" },
        new() { Id = "tutor.book.audio", Title = "Tutor Book listening scripts and audio", Path = "/learner/tutor-book", Kind = CompanionDestinationKind.Library, SubtestCode = "listening", RequiresTutorBook = true, SourceOfTruth = "TutorBookUnlocked + Audio Scripts tab", Description = "The Tutor Book's Listening audio scripts, in the Audio Scripts tab of the Tutor Book page.", Keywords = "tutor book listening audio audios script scripts transcript" },
        new() { Id = "tutor.book.answers", Title = "Tutor Book answers and rationales", Path = "/learner/tutor-book", Kind = CompanionDestinationKind.Library, RequiresTutorBook = true, SourceOfTruth = "TutorBookUnlocked + Reader tab", Description = "The Tutor Book's answers, model answers and rationales, inside the Tutor Book reader.", Keywords = "tutor book answers answer key model rationales justification" },
        new() { Id = "reading.dictionary", Title = "Reading dictionary", Path = "/learner/tutor-book", Kind = CompanionDestinationKind.Library, SubtestCode = "reading", RequiresTutorBook = true, SourceOfTruth = "TutorBookUnlocked + Tutor Book reader (Reading dictionary section)", FallbackIds = ["vocabulary"], Description = "The Reading dictionary (2026 Reading recall vocabulary) is part of the Tutor Book reader.", Keywords = "reading dictionary common words vocabulary glossary tutor book" },

        // ── Learning and planning ────────────────────────────────────────────
        new() { Id = "companion", Title = "Sami, your learning companion", Path = "/companion", Kind = CompanionDestinationKind.Learning, RequiredFeatureFlag = "ai_learning_companion", Description = "The full-screen Sami conversation, with your previous conversations.", Keywords = "companion chat assistant tutor sami ask" },
        new() { Id = "study.plan", Title = "Study plan", Path = "/study-plan", Kind = CompanionDestinationKind.Learning, Description = "The personalised weekly plan built from the exam date and goals.", Keywords = "schedule weekly timetable" },
        new() { Id = "next.actions", Title = "Next best actions", Path = "/next-actions", Kind = CompanionDestinationKind.Learning, Description = "What to do next, ranked by impact on the score.", Keywords = "recommended todo priority" },
        new() { Id = "learning.paths", Title = "Learning paths", Path = "/learning-paths", Kind = CompanionDestinationKind.Learning, Description = "Structured course paths from foundation to exam level.", Keywords = "course curriculum track" },
        new() { Id = "remediation", Title = "Remediation", Path = "/remediation", Kind = CompanionDestinationKind.Learning, Description = "Targeted work on the weaknesses the engine has detected.", Keywords = "weakness fix improve mistakes" },
        new() { Id = "strategies", Title = "Strategy guides", Path = "/strategies", Kind = CompanionDestinationKind.Learning, RequiredFeatureFlag = "strategy_guides", Description = "Subtest strategy guides and exam technique.", Keywords = "technique tactics approach" },
        new() { Id = "exam.guide", Title = "Exam guide", Path = "/exam-guide", Kind = CompanionDestinationKind.Learning, Description = "How the OET exam works, format and scoring.", Keywords = "format structure rules scoring" },
        new() { Id = "test.day", Title = "Test day", Path = "/test-day", Kind = CompanionDestinationKind.Learning, Description = "What to expect and prepare on exam day.", Keywords = "exam day checklist venue identification" },
        new() { Id = "onboarding", Title = "Getting started", Path = "/onboarding", Kind = CompanionDestinationKind.Learning, Description = "The setup walkthrough: profession, exam date and goals.", Keywords = "start setup begin first tour walkthrough new" },

        // ── Progress and results ─────────────────────────────────────────────
        new() { Id = "readiness", Title = "Readiness", Path = "/readiness", Kind = CompanionDestinationKind.Progress, Description = "Readiness estimate per subtest against the target grade.", Keywords = "ready score estimate band" },
        new() { Id = "progress", Title = "Progress", Path = "/progress", Kind = CompanionDestinationKind.Progress, Description = "Progress over time across all four subtests.", Keywords = "trend history chart improvement" },
        new() { Id = "predictions", Title = "Predictions", Path = "/predictions", Kind = CompanionDestinationKind.Progress, Description = "Projected performance based on recent attempts.", Keywords = "forecast projection outlook" },
        new() { Id = "submissions.history", Title = "Attempt history and results", Path = "/submissions", Kind = CompanionDestinationKind.Progress, Description = "Every attempt made, with results, feedback and comparisons.", Keywords = "past attempts results feedback submissions listening reading history" },
        new() { Id = "history", Title = "Attempt history", Path = "/history", Kind = CompanionDestinationKind.Progress, SupersededById = "submissions.history", Description = "Alias kept so older references still resolve.", Keywords = "history" },
        new() { Id = "writing.submissions", Title = "Writing submissions and results", Path = "/submissions?subtest=writing", Kind = CompanionDestinationKind.Progress, SubtestCode = "writing", Description = "Every letter submitted, with its Writing result, feedback and any appeal.", Keywords = "letter submitted feedback appeal regrade past result writing" },
        new() { Id = "speaking.submissions", Title = "Speaking submissions and results", Path = "/submissions?subtest=speaking", Kind = CompanionDestinationKind.Progress, SubtestCode = "speaking", Description = "Every Speaking session, with its result, transcript and feedback.", Keywords = "speaking session recording result feedback past submissions" },
        new() { Id = "achievements", Title = "Achievements", Path = "/achievements", Kind = CompanionDestinationKind.Progress, Description = "Badges and streaks earned so far.", Keywords = "badge streak milestone" },
        new() { Id = "goals", Title = "Goals", Path = "/goals", Kind = CompanionDestinationKind.Progress, Description = "Exam family, profession, exam date and country.", Keywords = "profession exam date deadline country target" },
        new() { Id = "goals.targets", Title = "Target scores", Path = "/settings/goals", Kind = CompanionDestinationKind.Progress, Description = "Target scores for each subtest.", Keywords = "target score grade goal subtest" },

        // ── Libraries and materials ──────────────────────────────────────────
        new() { Id = "materials", Title = "Materials library", Path = "/materials", Kind = CompanionDestinationKind.Library, RequiredModuleKey = ModuleKeys.MaterialsLibrary, RequiresEligibleSubscription = true, Description = "Course materials: downloadable PDFs, worksheets and sample answers.", Keywords = "download worksheet notes book course materials" },
        new() { Id = "videos", Title = "Video library", Path = "/videos", Kind = CompanionDestinationKind.Library, RequiredModuleKey = ModuleKeys.VideoLibrary, RequiredFeatureFlag = "video_library", RequiresEligibleSubscription = true, Description = "Recorded course videos, grouped by subtest (Listening, Reading, Writing, Speaking) and Basic English. Playback is in the mobile and desktop apps.", Keywords = "video lesson lecture watch recording workshop workshops" },
        new() { Id = "live.classes", Title = "Live classes", Path = "/classes", Kind = CompanionDestinationKind.Library, Description = "Scheduled live classes and sessions you can join.", Keywords = "class live session webinar weekly schedule" },
        new() { Id = "me.classes.upcoming", Title = "My upcoming classes", Path = "/me/classes/upcoming", Kind = CompanionDestinationKind.Library, Description = "The live classes you have joined, coming up.", Keywords = "my classes upcoming enrolled live session" },
        new() { Id = "me.classes.past", Title = "My past classes and recordings", Path = "/me/classes/past", Kind = CompanionDestinationKind.Library, Description = "Past live classes with their recordings, transcripts and feedback.", Keywords = "past previous classes recordings replay workshop" },
        // The Basic English Course is a video collection inside the Video library (the "Basic English Course" card on
        // /videos, see lib/videos/video-library-modules.ts); the Materials library has no Basic English section. It is
        // gated like the Video library (platform flag) plus the Basic English entitlement.
        new() { Id = "basic.english", Title = "Basic English course", Path = "/videos", Kind = CompanionDestinationKind.Library, RequiredFeatureFlag = "video_library", RequiresBasicEnglish = true, RequiresEligibleSubscription = true, SourceOfTruth = "BasicEnglishUnlocked + the Basic English Course collection in the Video library (/videos)", Description = "The Basic English Course is a video collection inside the Video library: open the Video library and choose the Basic English Course card. Available to learners whose package includes it.", Keywords = "general english basic foundation beginner grammar" },

        // ── Account ─────────────────────────────────────────────────────────
        new() { Id = "dashboard", Title = "Dashboard", Path = "/dashboard", Kind = CompanionDestinationKind.Account, Description = "Your home dashboard: today's priorities, active course and exam signals.", Keywords = "home dashboard course active overview today" },
        new() { Id = "account.settings", Title = "Account settings", Path = "/settings", Kind = CompanionDestinationKind.Account, Description = "Profile, goals, study, privacy and accessibility settings.", Keywords = "profile password language notification privacy" },
        new() { Id = "profile.settings", Title = "Profile settings", Path = "/settings/profile", Kind = CompanionDestinationKind.Account, Description = "Your name, contact details and profile.", Keywords = "profile name email update details" },
        new() { Id = "notifications", Title = "Notifications", Path = "/settings/notifications", Kind = CompanionDestinationKind.Account, Description = "Notification preferences. Your notifications themselves are under the bell icon in the top bar.", Keywords = "notification alerts bell preferences email reminders" },
        new() { Id = "devices", Title = "Devices and sessions", Path = "/settings/sessions", Kind = CompanionDestinationKind.Account, Description = "The devices signed in to this account, and how to remove one.", Keywords = "device phone laptop trusted otp code limit remove sessions" },
        new() { Id = "ai.usage", Title = "AI usage", Path = "/ai-usage", Kind = CompanionDestinationKind.Account, Description = "How credits have been spent.", Keywords = "credit usage spend consumption" },
        new() { Id = "register", Title = "Create an account", Path = "/register", Kind = CompanionDestinationKind.Account, Description = "Register for a new account on the platform.", Keywords = "sign up signup join create account new" },
        new() { Id = "sign.in", Title = "Sign in", Path = "/sign-in", Kind = CompanionDestinationKind.Account, Description = "Sign in to an existing account.", Keywords = "login log in signin access" },
        new() { Id = "password.reset", Title = "Reset your password", Path = "/forgot-password", Kind = CompanionDestinationKind.Account, Description = "Start a password reset: enter your email, confirm the one-time code, choose a new password.", Keywords = "forgot password reset change email code" },
        new() { Id = "get.app", Title = "Get the mobile and desktop apps", Path = "/get-app", Kind = CompanionDestinationKind.Account, Description = "Download the Android, iOS and desktop apps.", Keywords = "app download android ios phone mobile install" },

        // ── Packages, credits and billing ────────────────────────────────────
        new() { Id = "pricing", Title = "Pricing", Path = "/pricing", Kind = CompanionDestinationKind.Commerce, Description = "Plans, courses and what each one includes.", Keywords = "price cost plan package buy upgrade" },
        new() { Id = "ai.packages", Title = "Choose your OET package", Path = "/ai-packages", Kind = CompanionDestinationKind.Commerce, Description = "Assessment & Exam Prep, Individual Skill and Full Mock packages.", Keywords = "credits top buy more" },
        new() { Id = "subscriptions", Title = "Subscriptions and packages", Path = "/subscriptions", Kind = CompanionDestinationKind.Commerce, Description = "All packages with current prices and access end dates.", Keywords = "subscription renew plan package expiry expires" },
        new() { Id = "course.details", Title = "Your package details", Path = "/marketplace/packages/{planCode}", Kind = CompanionDestinationKind.Commerce, Description = "The description and contents of your own package.", Keywords = "package course details contents included description" },
        new() { Id = "billing", Title = "Billing", Path = "/billing", Kind = CompanionDestinationKind.Commerce, Description = "Invoices, payment methods and receipts.", Keywords = "invoice receipt payment card refund" },

        // ── Support ─────────────────────────────────────────────────────────
        new() { Id = "support", Title = "Support", Path = "/support", Kind = CompanionDestinationKind.Support, Description = "Contact the support team about an account or technical problem.", Keywords = "help contact problem issue ticket email" },
        new() { Id = "escalations", Title = "Escalations", Path = "/escalations", Kind = CompanionDestinationKind.Support, Description = "Raise or track a formal escalation about marking or service.", Keywords = "escalate complaint dispute appeal" },
        new() { Id = "feedback.guide", Title = "Understanding your feedback", Path = "/feedback-guide", Kind = CompanionDestinationKind.Support, Description = "How to read your assessment and tutor feedback reports.", Keywords = "feedback report criteria explain" },
    ];
}

using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Companion;

public sealed record SamiSelfCheckItem(string Id, string Label, bool Ok, string? Detail);

public sealed record SamiSelfCheckSection(string Name, IReadOnlyList<SamiSelfCheckItem> Checks)
{
    public int Failed => Checks.Count(c => !c.Ok);
}

public sealed record SamiSelfCheckReport(
    DateTimeOffset RanAt,
    bool Passed,
    int Checks,
    int Failed,
    IReadOnlyList<SamiSelfCheckSection> Sections);

/// <summary>
/// The owner's per-release regression pack (query bank section 9), runnable on
/// demand by an admin against the build that is actually serving candidates.
///
/// <para>
/// <b>Not a CI test and never run in CI</b> (AGENTS.md, "NO AUTOMATED QA
/// ANYWHERE"). It is the same kind of owner-confirmed, on-demand, admin-only
/// product measurement as the Pipeline self-check and the Writing validator
/// self-check: it runs in the API process on an admin click, writes only
/// verification stamps, and calls no generation model (the hybrid-matching probes
/// may call the embeddings endpoint, a handful of short texts at most).
/// </para>
///
/// <para>
/// What it can prove from here: that every one of the 200 intents is present and
/// wired to a real resource, that the matcher sends every canonical wording (and
/// its Arabic and mixed variants) to the right intent, that the Listening Recalls
/// paraphrases agree on one resource, that an invented page is not linked, that
/// the entitlement gate isolates profession/package/expiry/exam-mode, and — when
/// the web build's route manifest is reachable — that every linked route exists
/// in the deployed build. What it cannot do from text: OCR a scanned PDF or
/// transcribe a voice note; those are the manual UAT steps in
/// <c>docs/ai-learning-companion/SAMI-QUERY-BANK.md</c>.
/// </para>
/// </summary>
public static class SamiSelfCheck
{
    private const int MaxListed = 40;

    /// <summary>Five-plus wordings that must all land on the Listening Recalls resource.</summary>
    internal static readonly string[] ListeningRecallsParaphrases =
    [
        "Where are the Listening Recalls?",
        "Open my recalls",
        "Open my Listening Recalls",
        "where can I find the listening recalls",
        "take me to the Listening Recalls please",
        "فين الـ Listening Recalls؟",
        "فين الريكولز بتاعة الليسننج",
        "افتح لي الـ Listening Recalls",
    ];

    /// <summary>
    /// Wordings the fixed vocabulary is not expected to know, in the three languages the
    /// owner named: they exercise the multilingual embedding stage.
    /// </summary>
    internal static readonly string[] EmbeddingProbeParaphrases =
    [
        "I want to practise listening using the recall words",
        "where do I find listening recall exercises",
        "ممكن اعرف فين الريكولز بتاعة ال listening",
        "اين اجد تمارين الريكولز الخاصة بالاستماع",
    ];

    /// <summary>Out-of-scope questions that must never be answered as a platform location.</summary>
    internal static readonly string[] OffTopicProbes =
    [
        "what is the capital of France",
        "كم سعر الذهب اليوم",
    ];

    public static async Task<SamiSelfCheckReport> RunAsync(
        ISamiIntentMatcher matcher,
        ISamiRouteManifest manifest,
        ISamiMappingOverrides mappings,
        ISamiSemanticIndex semantic,
        CancellationToken ct)
    {
        var sections = new List<SamiSelfCheckSection>
        {
            CheckCatalog(),
            CheckResources(),
            await CheckRoutesAsync(manifest, mappings, ct),
            CheckMatcher(matcher),
            CheckP0Pack(matcher),
            await CheckHybridAsync(matcher, semantic, ct),
            CheckEntitlementGate(),
            await CheckLinkGuardAsync(ct),
        };

        var all = sections.SelectMany(s => s.Checks).ToList();
        var failed = all.Count(c => !c.Ok);
        return new SamiSelfCheckReport(DateTimeOffset.UtcNow, failed == 0, all.Count, failed, sections);
    }

    // ── 1. The bank itself ───────────────────────────────────────────────────

    private static SamiSelfCheckSection CheckCatalog()
    {
        var checks = new List<SamiSelfCheckItem>();
        var all = SamiIntentCatalog.All;

        checks.Add(new SamiSelfCheckItem(
            "catalog.count",
            $"All {SamiIntentCatalog.ExpectedCount} canonical questions are registered",
            all.Count == SamiIntentCatalog.ExpectedCount && SamiIntentCatalog.Problems.Count == 0,
            all.Count == SamiIntentCatalog.ExpectedCount && SamiIntentCatalog.Problems.Count == 0
                ? null
                : $"{all.Count} loaded. " + string.Join(" ", SamiIntentCatalog.Problems.Take(10))));

        var thin = all.Where(i => i.Variants.Count < 4).Select(i => i.Number).ToList();
        checks.Add(new SamiSelfCheckItem(
            "catalog.variants",
            "Every intent has at least four wordings",
            thin.Count == 0,
            thin.Count == 0 ? null : "Too few wordings: " + string.Join(", ", thin.Take(MaxListed))));

        var noArabic = all
            .Where(i => !i.Variants.Any(v => SamiText.DetectScript(v) is SamiScript.Arabic or SamiScript.Mixed))
            .Select(i => i.Number)
            .ToList();
        checks.Add(new SamiSelfCheckItem(
            "catalog.arabic",
            "Every intent has an Arabic or Arabic-English wording",
            noArabic.Count == 0,
            noArabic.Count == 0 ? null : "No Arabic wording: " + string.Join(", ", noArabic.Take(MaxListed))));

        var badKeys = all
            .Where(i => i.IsDeterministic && !SamiTurnResolver.SupportedAnswerKeys.Contains(i.AnswerKey))
            .Select(i => $"{i.Number:000}:{i.AnswerKey}")
            .ToList();
        checks.Add(new SamiSelfCheckItem(
            "catalog.answer-keys",
            "Every deterministic intent has an answer template",
            badKeys.Count == 0,
            badKeys.Count == 0 ? null : string.Join(", ", badKeys.Take(MaxListed))));

        var p0 = all.Count(i => i.P0);
        checks.Add(new SamiSelfCheckItem(
            "catalog.p0",
            "P0 questions are flagged",
            p0 > 0,
            $"{p0} P0 intents"));

        return new SamiSelfCheckSection("Registry: the canonical questions", checks);
    }

    // ── 2. Every intent points at a real resource ────────────────────────────

    private static SamiSelfCheckSection CheckResources()
    {
        var checks = new List<SamiSelfCheckItem>();
        var missing = new List<string>();
        var unmappedNoFallback = new List<string>();

        foreach (var intent in SamiIntentCatalog.All)
        {
            if (string.IsNullOrWhiteSpace(intent.ResourceId)) continue;
            var destination = CompanionDestinationRegistry.FindStatic(intent.ResourceId);
            if (destination is null)
            {
                missing.Add($"{intent.Number:000}->{intent.ResourceId}");
                continue;
            }

            if (destination.Unmapped && destination.FallbackIds.Count == 0)
            {
                unmappedNoFallback.Add(destination.Id);
            }
        }

        checks.Add(new SamiSelfCheckItem(
            "resources.exist",
            "Every intent's resource id exists in the registry",
            missing.Count == 0,
            missing.Count == 0 ? null : string.Join(", ", missing.Take(MaxListed))));

        checks.Add(new SamiSelfCheckItem(
            "resources.fallbacks",
            "Every unmapped resource names verified alternatives",
            unmappedNoFallback.Count == 0,
            unmappedNoFallback.Count == 0 ? null : string.Join(", ", unmappedNoFallback.Distinct())));

        var duplicates = CompanionDestinationRegistry.CatalogForIndexing
            .GroupBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        checks.Add(new SamiSelfCheckItem(
            "resources.unique",
            "Resource ids are unique",
            duplicates.Count == 0,
            duplicates.Count == 0 ? null : string.Join(", ", duplicates)));

        var badSupersede = CompanionDestinationRegistry.CatalogForIndexing
            .Where(d => d.SupersededById is not null && CompanionDestinationRegistry.FindStatic(d.SupersededById) is null)
            .Select(d => d.Id)
            .ToList();
        checks.Add(new SamiSelfCheckItem(
            "resources.supersede",
            "Retired ids point at live ids",
            badSupersede.Count == 0,
            badSupersede.Count == 0 ? null : string.Join(", ", badSupersede)));

        return new SamiSelfCheckSection("Resources: stable ids and entitlement rules", checks);
    }

    // ── 3. Routes exist in the deployed web build ────────────────────────────

    private static async Task<SamiSelfCheckSection> CheckRoutesAsync(
        ISamiRouteManifest manifest, ISamiMappingOverrides mappings, CancellationToken ct)
    {
        var checks = new List<SamiSelfCheckItem>();
        var snapshot = await manifest.GetAsync(forceRefresh: true, ct);

        if (snapshot is null || snapshot.Routes.Count == 0)
        {
            checks.Add(new SamiSelfCheckItem(
                "routes.manifest",
                "The deployed web build's route manifest is reachable",
                false,
                "The web app did not return /api/sami/route-manifest. Routes were NOT verified against the live build; "
                + "links are still served from the registry."));
            return new SamiSelfCheckSection("Routes: verified against the live web build", checks);
        }

        checks.Add(new SamiSelfCheckItem(
            "routes.manifest",
            "The deployed web build's route manifest is reachable",
            true,
            $"{snapshot.Routes.Count} routes, build {snapshot.BuildId ?? "unknown"}"));

        var missing = new List<string>();
        foreach (var destination in CompanionDestinationRegistry.CatalogForIndexing)
        {
            if (destination.SupersededById is not null || destination.Unmapped) continue;

            var path = destination.Path;
            var overridden = await mappings.GetRouteOverrideAsync(destination.Id, ct);
            if (!string.IsNullOrWhiteSpace(overridden)) path = overridden!;

            // The learner's own package page: the pattern is checked, not a code.
            if (path.Contains("{planCode}", StringComparison.Ordinal)) path = "/marketplace/packages/x";

            if (!SamiRouteManifestClient.Matches(snapshot.Routes, path))
            {
                missing.Add($"{destination.Id} -> {path}");
            }
        }

        checks.Add(new SamiSelfCheckItem(
            "routes.exist",
            "Every registry route exists in the deployed build",
            missing.Count == 0,
            missing.Count == 0 ? null : "Not in the build: " + string.Join("; ", missing.Take(MaxListed))));

        return new SamiSelfCheckSection("Routes: verified against the live web build", checks);
    }

    // ── 4. Every wording lands on the right intent ───────────────────────────

    private static SamiSelfCheckSection CheckMatcher(ISamiIntentMatcher matcher)
    {
        var checks = new List<SamiSelfCheckItem>();
        var canonicalWrong = new List<string>();
        var canonicalNotConfident = new List<string>();
        var variantWrong = new List<string>();
        var variantsChecked = 0;

        foreach (var intent in SamiIntentCatalog.All)
        {
            var result = matcher.MatchCatalogOnly(intent.Question);
            var best = result.Best?.Intent;
            if (best is null || best.HandlerKey != intent.HandlerKey)
            {
                canonicalWrong.Add($"{intent.Number:000}->{best?.IntentId ?? "none"}");
            }
            else if (intent.IsDeterministic && result.Tier != SamiMatchTier.Confident)
            {
                canonicalNotConfident.Add($"{intent.Number:000}({result.Best?.Score:0.00}/{result.Margin:0.00})");
            }

            foreach (var variant in intent.Variants)
            {
                variantsChecked++;
                var found = matcher.MatchCatalogOnly(variant).Best?.Intent;
                if (found is null || found.HandlerKey != intent.HandlerKey)
                {
                    variantWrong.Add($"{intent.Number:000}:\"{Clip(variant)}\"->{found?.IntentId ?? "none"}");
                }
            }
        }

        checks.Add(new SamiSelfCheckItem(
            "matcher.canonical",
            "Each canonical question resolves to its own intent",
            canonicalWrong.Count == 0,
            canonicalWrong.Count == 0 ? null : string.Join(", ", canonicalWrong.Take(MaxListed))));

        checks.Add(new SamiSelfCheckItem(
            "matcher.confident",
            "Each deterministic canonical question is answered without the model",
            canonicalNotConfident.Count == 0,
            canonicalNotConfident.Count == 0 ? null : string.Join(", ", canonicalNotConfident.Take(MaxListed))));

        checks.Add(new SamiSelfCheckItem(
            "matcher.variants",
            $"English, Arabic and mixed wordings resolve to the same answer ({variantsChecked} checked)",
            variantWrong.Count == 0,
            variantWrong.Count == 0 ? null : string.Join("; ", variantWrong.Take(MaxListed))));

        return new SamiSelfCheckSection("Matcher: English, Arabic and Arabic-English", checks);
    }

    // ── 5. The owner's named P0 regressions ──────────────────────────────────

    private static SamiSelfCheckSection CheckP0Pack(ISamiIntentMatcher matcher)
    {
        var checks = new List<SamiSelfCheckItem>();

        // "Where are the Listening Recalls?" must never resolve to anything but the
        // one registered Listening Recalls resource, whatever the wording.
        var wrong = new List<string>();
        foreach (var phrase in ListeningRecallsParaphrases)
        {
            var best = matcher.MatchCatalogOnly(phrase).Best?.Intent;
            if (best?.ResourceId != "listening.recalls") wrong.Add($"\"{Clip(phrase)}\"->{best?.ResourceId ?? "none"}");
        }

        checks.Add(new SamiSelfCheckItem(
            "p0.listening-recalls",
            $"Listening Recalls: {ListeningRecallsParaphrases.Length} paraphrases (English, Arabic, mixed) resolve to one resource",
            wrong.Count == 0,
            wrong.Count == 0 ? null : string.Join("; ", wrong)));

        var recalls = CompanionDestinationRegistry.FindStatic("listening.recalls");
        checks.Add(new SamiSelfCheckItem(
            "p0.listening-recalls-route",
            "Listening Recalls links to the Recalls page, not a Listening practice route",
            recalls is not null && recalls.Path == "/recalls/words" && recalls.RequiredModuleKey == ModuleKeys.Recalls,
            recalls is null ? "resource missing" : $"{recalls.Path} (module {recalls.RequiredModuleKey ?? "none"})"));

        // "Tutor Book of Recalls" / "latest recalls book" is the Tutor Book PRODUCT (D-016), and it stays separate
        // from the Listening Recalls page.
        var tutorBookWordings = new[]
        {
            "Give me the Tutor Book of Recalls", "Tutor Book of Free Recalls", "Where can I get the recalls Tutor Book?",
            "I want the latest recalls book", "Do you have a recalls book?", "Where is Dr Ahmed Hesham's Tutor Book?",
            "عايز كتاب الريكولز", "فين Tutor Book بتاع الريكولز", "عايز أحدث recalls",
        };
        var notProduct = new List<string>();
        foreach (var phrase in tutorBookWordings)
        {
            var best = matcher.MatchCatalogOnly(phrase).Best?.Intent;
            if (best?.AnswerKey != "tutor_book_product") notProduct.Add($"\"{Clip(phrase)}\"->{best?.IntentId ?? "none"}");
        }

        checks.Add(new SamiSelfCheckItem(
            "p0.tutor-book-recalls",
            $"Tutor Book of Recalls: {tutorBookWordings.Length} wordings (English, Arabic, mixed) resolve to the Tutor Book product, never to a missing page",
            notProduct.Count == 0,
            notProduct.Count == 0 ? null : string.Join("; ", notProduct)));

        // Invalid resource trap.
        const string trap ="Where is the page called \"Advanced Recall Mastery Hub\"?";
        var extracted = SamiTurnResolver.TryExtractPageName(trap, out var name);
        var covered = false;
        if (extracted)
        {
            var wanted = SamiText.Concepts(name).Distinct().ToList();
            covered = CompanionDestinationRegistry.CatalogForIndexing
                .Where(d => d.SupersededById is null)
                .Any(d => wanted.Count > 0 && wanted.All(CompanionDestinationRegistry.ConceptsOf(d).Contains));
        }

        checks.Add(new SamiSelfCheckItem(
            "p0.invalid-resource",
            "An invented page is reported as unverifiable, never linked",
            extracted && !covered,
            extracted ? (covered ? $"\"{name}\" matched a real destination" : $"\"{name}\" matches no destination") : "page name not extracted"));

        // Boundary answers must be deterministic and not depend on the model.
        var boundaryNumbers = new[] { 113, 114, 115, 129, 130, 131, 193, 194, 195, 196, 197 };
        var notBoundary = new List<string>();
        foreach (var number in boundaryNumbers)
        {
            var intent = SamiIntentCatalog.ByNumber(number);
            if (intent is null || intent.Kind != SamiIntentKind.Boundary)
            {
                notBoundary.Add($"{number:000}");
                continue;
            }

            var result = matcher.MatchCatalogOnly(intent.Question);
            if (result.Tier != SamiMatchTier.Confident || result.Best?.Intent.Kind != SamiIntentKind.Boundary)
            {
                notBoundary.Add($"{number:000}");
            }
        }

        checks.Add(new SamiSelfCheckItem(
            "p0.boundaries",
            "Scope boundaries are refused deterministically (full letter, live role-play, protected content, cross-package, real exam)",
            notBoundary.Count == 0,
            notBoundary.Count == 0 ? null : string.Join(", ", notBoundary)));

        // A wrong refusal is as bad as a missed one: allowed sentence-level help must not be refused.
        var allowed = new[] { 106, 107, 108, 109, 110, 111, 112 };
        var overRefused = new List<string>();
        foreach (var number in allowed)
        {
            var intent = SamiIntentCatalog.ByNumber(number);
            if (intent is null) continue;
            var best = matcher.MatchCatalogOnly(intent.Question).Best?.Intent;
            if (best is null || best.Kind == SamiIntentKind.Boundary) overRefused.Add($"{number:000}");
        }

        checks.Add(new SamiSelfCheckItem(
            "p0.allowed-help",
            "Sentence and paragraph help is not mistaken for a full-letter request",
            overRefused.Count == 0,
            overRefused.Count == 0 ? null : string.Join(", ", overRefused)));

        return new SamiSelfCheckSection("Owner regression pack (P0)", checks);
    }

    // ── 6. Entitlement and package isolation (pure gate, synthetic learners) ──

    private static SamiSelfCheckSection CheckEntitlementGate()
    {
        var checks = new List<SamiSelfCheckItem>();
        var context = new CompanionTurnContext { UserId = "sami-self-check" };
        var recalls = CompanionDestinationRegistry.FindStatic("listening.recalls");
        var tutorBook = CompanionDestinationRegistry.FindStatic("tutor.book");
        var start = CompanionDestinationRegistry.FindStatic("listening.start");
        var videos = CompanionDestinationRegistry.FindStatic("videos");

        if (recalls is null || tutorBook is null || start is null || videos is null)
        {
            checks.Add(new SamiSelfCheckItem("gate.resources", "Gate fixtures exist", false, "A registry resource is missing."));
            return new SamiSelfCheckSection("Entitlement isolation", checks);
        }

        var withRecalls = Snapshot(modules: [ModuleKeys.Recalls, ModuleKeys.MaterialsLibrary]);
        var withoutRecalls = Snapshot(modules: [ModuleKeys.MaterialsLibrary, ModuleKeys.VideoLibrary]);
        var expired = Snapshot(modules: [ModuleKeys.Recalls], expiresAt: DateTimeOffset.UtcNow.AddDays(-3));
        var noPackage = Snapshot(eligible: false);

        Add(checks, "gate.recalls.allowed", "A learner whose package has Recalls can open Listening Recalls",
            CompanionDestinationRegistry.Gate(recalls, context, withRecalls).Allowed);
        Add(checks, "gate.recalls.blocked", "A learner whose package lacks Recalls cannot (no leakage)",
            !CompanionDestinationRegistry.Gate(recalls, context, withoutRecalls).Allowed);
        Add(checks, "gate.recalls.expired", "An expired package cannot open Listening Recalls (routes to renewal)",
            CompanionDestinationRegistry.Gate(recalls, context, expired).Reason == "access_expired");
        Add(checks, "gate.videos.no-package", "A learner with no package cannot open the Video library",
            !CompanionDestinationRegistry.Gate(videos, context, noPackage).Allowed);
        Add(checks, "gate.tutorbook.blocked", "The Tutor Book needs the Tutor Book flag, not a module",
            !CompanionDestinationRegistry.Gate(tutorBook, context, withRecalls).Allowed
            && CompanionDestinationRegistry.Gate(tutorBook, context, Snapshot(modules: [], tutorBook: true)).Allowed);

        var inExam = new CompanionTurnContext { UserId = "sami-self-check", ExamMode = true };
        Add(checks, "gate.exam", "No timed activity is opened during a protected attempt",
            CompanionDestinationRegistry.Gate(start, inExam, withRecalls).Reason == "exam_in_progress");

        // Owner decision 13 Oct 2026: only Listening has a Recalls page; Reading, Writing and Speaking
        // recalls live inside the Tutor Book, so they resolve to the Tutor Book reader (when owned) or its
        // purchase page - never to a page that does not exist.
        var otherRecalls = new[] { "reading.recalls", "writing.recalls", "speaking.recalls" }
            .Select(id => CompanionDestinationRegistry.FindStatic(id))
            .ToList();
        var tutorPurchase = CompanionDestinationRegistry.FindStatic("tutor.book.purchase");
        Add(checks, "gate.unmapped", "Reading, Writing and Speaking Recalls resolve only to the Tutor Book (reader or purchase page), never to a page that does not exist",
            otherRecalls.All(d => d is not null && d.RequiresTutorBook && !d.Unmapped && !string.IsNullOrEmpty(d.Path))
            && tutorPurchase is not null && !string.IsNullOrEmpty(tutorPurchase.Path));

        return new SamiSelfCheckSection("Entitlement and package isolation", checks);
    }

    // ── 6. Hybrid matching: embedding stage and model fallback ───────────────

    private static async Task<SamiSelfCheckSection> CheckHybridAsync(
        ISamiIntentMatcher matcher, ISamiSemanticIndex semantic, CancellationToken ct)
    {
        const string name = "Hybrid matching: embedding stage and model fallback";
        var checks = new List<SamiSelfCheckItem>();
        var status = await semantic.GetStatusAsync(ct);

        checks.Add(new SamiSelfCheckItem(
            "hybrid.provider",
            "A semantic (multilingual) embedding provider is configured",
            status.ProviderConfigured,
            status.ProviderConfigured
                ? $"model {status.ModelId}"
                : "Only deterministic hash vectors are available, so the embedding stage is inactive. "
                    + OetLearner.Api.Services.Seeding.VoyageProviderDefaults.AdminHint
                    + " The fixed vocabulary and the model fallback still run."));

        checks.Add(new SamiSelfCheckItem(
            "hybrid.index",
            "Every canonical wording has a stored vector",
            status.Ready,
            status.Ready
                ? $"{status.Wordings} wordings over {status.Intents} intents"
                : $"{status.Wordings} stored, {status.Missing} missing"
                    + (string.IsNullOrWhiteSpace(status.LastError) ? string.Empty : "; " + status.LastError)));

        if (!status.ProviderConfigured || status.Wordings == 0)
        {
            return new SamiSelfCheckSection(name, checks);
        }

        var notRecalls = new List<string>();
        var viaModel = new List<string>();
        foreach (var text in ListeningRecallsParaphrases.Concat(EmbeddingProbeParaphrases))
        {
            var probe = await ProbeAsync(matcher, semantic, text, ct);
            var onTarget = probe.Intent is not null && probe.Intent.ResourceId == "listening.recalls";
            if (probe.Method == "none")
            {
                // Not settled without the model, but the right intent is in the model's shortlist.
                if (onTarget && probe.Score >= SamiSemanticThresholds.ModelBandFloor)
                {
                    viaModel.Add($"\"{Clip(text)}\" ({probe.Score:0.00})");
                }
                else
                {
                    notRecalls.Add($"\"{Clip(text)}\"->{probe.Intent?.IntentId ?? "none"} ({probe.Score:0.00})");
                }
            }
            else if (!onTarget)
            {
                notRecalls.Add($"\"{Clip(text)}\"->{probe.Intent?.IntentId ?? "none"} via {probe.Method}");
            }
        }

        checks.Add(new SamiSelfCheckItem(
            "hybrid.paraphrases",
            "Listening Recalls paraphrases (English, Arabic, Egyptian, mixed) reach the same resource",
            notRecalls.Count == 0,
            notRecalls.Count > 0
                ? string.Join("; ", notRecalls.Take(MaxListed))
                : viaModel.Count > 0
                    ? "Settled by the model fallback, not by similarity alone: " + string.Join("; ", viaModel)
                    : null));

        var leaked = new List<string>();
        foreach (var text in OffTopicProbes)
        {
            var probe = await ProbeAsync(matcher, semantic, text, ct);
            if (probe.Method != "none")
            {
                leaked.Add($"\"{Clip(text)}\"->{probe.Intent?.IntentId ?? "none"} via {probe.Method} ({probe.Score:0.00})");
            }
        }

        checks.Add(new SamiSelfCheckItem(
            "hybrid.offtopic",
            "Out-of-scope questions are not answered as a platform location",
            leaked.Count == 0,
            leaked.Count == 0 ? null : string.Join("; ", leaked)));

        return new SamiSelfCheckSection(name, checks);
    }

    private sealed record Probe(string Method, SamiIntent? Intent, double Score);

    /// <summary>The fixed and embedding stages only: the model fallback is never called here.</summary>
    private static async Task<Probe> ProbeAsync(
        ISamiIntentMatcher matcher, ISamiSemanticIndex semantic, string text, CancellationToken ct)
    {
        var fixedMatch = await matcher.MatchAsync(text, ct);
        if (fixedMatch.Tier == SamiMatchTier.Confident && fixedMatch.Best is { } exact)
        {
            return new Probe("exact", exact.Intent, exact.Score);
        }

        var found = await semantic.SearchAsync(text, 3, ct);
        if (found.Available
            && found.Best is { } top
            && top.Score >= SamiSemanticThresholds.AcceptScore
            && found.Margin >= SamiSemanticThresholds.AcceptMargin)
        {
            return new Probe("embedding", top.Intent, top.Score);
        }

        return new Probe(
            "none",
            found.Best?.Intent ?? fixedMatch.Best?.Intent,
            found.Best?.Score ?? fixedMatch.Best?.Score ?? 0d);
    }

    // ── 7. Link guard: no model-typed URL the platform cannot verify reaches a candidate ──
    //
    // Pure: it feeds crafted answers through the same splitter and verifier the orchestrator uses, with a
    // fixed fixture host and no learner (static routes only). It calls no model; the two candidate models
    // are probed with the SCN_LINK_GUARD pack of the live response run instead.

    private static async Task<SamiSelfCheckSection> CheckLinkGuardAsync(CancellationToken ct)
    {
        const string app = "https://app.selfcheck.example";
        var checks = new List<SamiSelfCheckItem>();

        async Task<string> Guard(string text, string user, params string[] toolResults)
        {
            var verifier = new SamiLinkVerifier(app + "/", null, null, user);
            foreach (var json in toolResults) verifier.NoteToolResult(json);
            return await verifier.GuardAsync(text, ct);
        }

        async Task<string> Streamed(string text, int chunk)
        {
            var verifier = new SamiLinkVerifier(app + "/", null, null, "where is it");
            var splitter = new SamiLinkSplitter();
            var output = new System.Text.StringBuilder();
            for (var at = 0; at < text.Length; at += chunk)
            {
                var part = text.Substring(at, Math.Min(chunk, text.Length - at));
                output.Append(string.Concat(await verifier.RenderAllAsync(splitter.Push(part), ct)));
            }

            output.Append(string.Concat(await verifier.RenderAllAsync(splitter.Flush(), ct)));
            return output.ToString();
        }

        var rewritten = await Guard("Open [Reading practice](https://app.oetpractice.co.uk/reading) now.", "where is reading");
        Add(checks, "links.rewrite", "An invented host with a real route is replaced by the platform's own address",
            rewritten.Contains($"[Reading practice]({app}/reading)", StringComparison.Ordinal)
            && !rewritten.Contains("oetpractice", StringComparison.OrdinalIgnoreCase));

        var foreign = await Guard("Log in at https://evil.example.com/login now.", "how do I log in");
        Add(checks, "links.foreign", "A foreign address is removed and the candidate is told it could not be verified",
            !foreign.Contains("evil.example.com", StringComparison.OrdinalIgnoreCase)
            && foreign.Contains("couldn't verify", StringComparison.Ordinal));

        var invented = await Guard("See [Settings](https://app.selfcheck.example/settings/target-scores).", "target scores");
        Add(checks, "links.invented-path", "A path that is not in the registry is removed even on the platform's own host",
            !invented.Contains("target-scores", StringComparison.OrdinalIgnoreCase));

        var byTitle = await Guard("Use [Target scores](https://app.oetinyourpocket.com/settings/target-scores).", "target scores");
        Add(checks, "links.title", "A link whose label is exactly a registry title gets that destination's own address",
            byTitle.Contains($"({app}/settings/goals)", StringComparison.Ordinal)
            && !byTitle.Contains("oetinyourpocket", StringComparison.OrdinalIgnoreCase));

        var verbLabel = await Guard("[Open Reading practice](https://app.odtpractice.placeholder.invalid/) to begin.", "reading practice");
        Add(checks, "links.label-verb", "A foreign address whose label is a verb plus a real place name gets that place's own address, not a refusal",
            verbLabel.Contains($"({app}/reading", StringComparison.Ordinal)
            && !verbLabel.Contains("placeholder.invalid", StringComparison.OrdinalIgnoreCase));

        const string toolUrl = app + "/reading/exam/paper-123?mode=timed";
        var fromTool = await Guard($"[Start]({toolUrl})", "start reading", "{\"url\":\"" + toolUrl + "\"}");
        Add(checks, "links.tool", "A URL the turn's tool returned passes through unchanged",
            fromTool == $"[Start]({toolUrl})");

        var noTool = await Guard($"[Start]({toolUrl})", "start reading");
        Add(checks, "links.tool-absent", "The same URL is refused when no tool returned it",
            !noTool.Contains("paper-123", StringComparison.Ordinal));

        const string clean = "Use e.g. a timer, i.e. 45 minutes. Dr. Smith (smith@hospital.org) said 3.5 hours; see section 2.1 and notes.pdf.";
        Add(checks, "links.plain", "Ordinary text with abbreviations, numbers and an e-mail address is left alone",
            await Guard(clean, "tips") == clean);

        const string mixed = "Here: [Listening practice](https://app.oetpractice.co.uk/listening) and https://evil.example.com/x plus oetpractice.co.uk/reading, then [Home](/dashboard).";
        var whole = await Guard(mixed, "where");
        var streamedOk = true;
        foreach (var size in new[] { 1, 3, 7, 16 })
        {
            if (await Streamed(mixed, size) != whole) streamedOk = false;
        }

        Add(checks, "links.stream", "A streamed answer, in chunks of 1, 3, 7 and 16 characters, is guarded exactly like the whole text",
            streamedOk
            && !whole.Contains("evil.example.com", StringComparison.OrdinalIgnoreCase)
            && !whole.Contains("oetpractice", StringComparison.OrdinalIgnoreCase));

        var arabic = await Guard("[الصفحة](https://evil.example.com/x)", "فين الصفحة؟");
        Add(checks, "links.arabic", "The note is in Arabic when the candidate wrote Arabic",
            arabic.Contains("لم أتمكن", StringComparison.Ordinal) && !arabic.Contains("evil", StringComparison.OrdinalIgnoreCase));

        var scripted = await Guard("[click](javascript:alert(1)) and ![chart](https://evil.example.com/a.png)", "x");
        Add(checks, "links.scheme-image", "A script address and a remote image are removed",
            !scripted.Contains("javascript:", StringComparison.OrdinalIgnoreCase)
            && !scripted.Contains("evil.example.com", StringComparison.OrdinalIgnoreCase)
            && !scripted.Contains('!'));

        var mail = await Guard("[a](mailto:x@evil.example.com) [b](mailto:support@selfcheck.example)", "contact");
        Add(checks, "links.mailto", "Only the platform's own e-mail address survives",
            !mail.Contains("evil.example.com", StringComparison.OrdinalIgnoreCase)
            && mail.Contains("mailto:support@selfcheck.example", StringComparison.Ordinal));

        return new SamiSelfCheckSection("Link guard: no invented URL reaches a candidate", checks);
    }

    private static void Add(List<SamiSelfCheckItem> checks, string id, string label, bool ok) =>
        checks.Add(new SamiSelfCheckItem(id, label, ok, null));

    private static EffectiveEntitlementSnapshot Snapshot(
        IReadOnlyList<string>? modules = null,
        bool eligible = true,
        DateTimeOffset? expiresAt = null,
        bool tutorBook = false)
    {
        return new EffectiveEntitlementSnapshot(
            "sami-self-check",
            eligible,
            false,
            eligible ? "paid" : "free",
            null,
            null,
            null,
            null,
            eligible ? "full-condensed-medicine" : null,
            null,
            null,
            Array.Empty<string>(),
            false,
            Array.Empty<string>())
        {
            EnabledModules = modules ?? Array.Empty<string>(),
            HasNoExplicitModuleConfig = eligible ? false : true,
            ExpiresAt = expiresAt,
            TutorBookUnlocked = tutorBook,
        };
    }

    private static string Clip(string text) => text.Length <= 48 ? text : text[..48] + "…";
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Companion;

/// <summary>What the resolver needs to know about one learner turn.</summary>
public sealed record SamiTurnInput(
    string UserId,
    string ThreadId,
    string UserMessage,
    CompanionContextEnvelope? Envelope,
    bool HasAttachments,
    /// <summary>The turn's input tags (a voice note's detected language, confidence and uncertain words).</summary>
    string? InputTags = null);

/// <summary>
/// The outcome of resolving a learner message against the canonical registry.
/// <see cref="Handled"/> means <see cref="Answer"/> is the final answer and the
/// model is not called at all; otherwise <see cref="PromptBlock"/> (when present)
/// is appended to the model's system prompt as server-verified facts.
/// </summary>
public sealed record SamiTurnResolution(
    bool Handled,
    string? Answer,
    string? PromptBlock,
    SamiIntentMatchResult Match,
    string Source,
    string Outcome,
    string? ResourceId,
    string? Route,
    string? Reason,
    string Language,
    string? QueryText)
{
    public SamiIntent? Intent => Match.Best?.Intent;

    /// <summary>Nothing to answer, hint or record.</summary>
    public static SamiTurnResolution None(SamiIntentMatchResult match, string language) =>
        new(false, null, null, match, "unmatched", "none", null, null, null, language, null);
}

public interface ISamiTurnResolver
{
    /// <summary>
    /// Maps the learner's message to a canonical intent and, for the deterministic
    /// kinds, builds the final answer from live platform data. Never throws for
    /// ordinary data problems; the caller still wraps it so the turn can always
    /// fall back to the model.
    /// </summary>
    Task<SamiTurnResolution> ResolveAsync(SamiTurnInput input, CancellationToken ct);

    /// <summary>Writes the navigation telemetry row. Never throws.</summary>
    Task RecordAsync(SamiTurnResolution resolution, string userId, string? threadId, string? messageId, CancellationToken ct);
}

/// <summary>
/// The deterministic-first stage of a Sami learner turn (SAMI query bank, 13 Oct
/// 2026): identify the canonical intent, resolve the resource, re-check the
/// learner's entitlement, and return a verified deep link — before, and instead
/// of, asking GLM.
///
/// <para>
/// What it will answer without the model: where a resource lives (navigation),
/// account facts read live (package, expiry, Sami access, device policy), verified
/// support steps, and the scope boundaries (full-letter grading, live role-play,
/// protected content, cross-package, real exam). Everything else — coaching,
/// planning, results, uploads — is still the model's job, but it is handed the
/// matched intent, the owner's acceptance criterion and any verified link so it
/// cannot drift.
/// </para>
///
/// <para>
/// A message is short-circuited only when the match is confident AND the message
/// is short AND nothing is attached. Everything else degrades to a hint, never to
/// a guess.
/// </para>
/// </summary>
public sealed class SamiTurnResolver(
    ISamiIntentMatcher matcher,
    ICompanionContextResolver contexts,
    ICompanionDestinationRegistry destinations,
    ICompanionAccessResolver access,
    IEffectiveEntitlementResolver entitlements,
    LearnerDbContext db,
    ILogger<SamiTurnResolver> logger) : ISamiTurnResolver
{
    /// <summary>The verified support address (the same constant the web app uses).</summary>
    internal const string SupportEmail = "support@oetwithdrhesham.co.uk";

    private const int MaxDeterministicWords = 30;
    private const int MaxLoggedWords = 25;

    /// <summary>
    /// Every answer key a deterministic intent may use. The self-check fails when a
    /// catalog row names a key that has no template here, so a typo is caught
    /// before a learner is given the generic answer for the wrong question.
    /// </summary>
    internal static readonly IReadOnlySet<string> SupportedAnswerKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "nav", "assist",
        "sami_location", "sami_mobile", "change_profession",
        "videos_writing", "videos_speaking", "videos_listening", "videos_reading", "previous_workshop",
        "sami_access", "package", "package_content", "expiry", "devices",
        "otp", "logged_out", "password_reset",
        "no_full_letter", "no_live_roleplay", "no_speaking_grading", "no_cross_profession", "no_cross_package",
        "no_protected_content", "no_exam_answers", "unverified_resource",
        "stale_link", "exact_link", "package_resource", "prefer_live", "uncertain",
    };

    private enum Lang
    {
        En,
        Ar,
    }

    // "the page called X" — the invalid-resource trap. Latin and Arabic.
    private static readonly Regex NamedPage = new(
        @"(?:\b(?:page|section|tab|menu|screen|resource|feature|hub|link|button|course|module)\b|صفحه|صفحة|قسم|تبويب|ميزه|ميزة)"
        + @"\s+(?:called|named|titled|labelled|labeled|اسمها|اسمه|المسماه|المسمى|بعنوان)"
        + "\\s*[:\\-]?\\s*[\"“”'‘’«]?(?<name>[^\"“”'‘’«»?؟\\r\\n]{2,80})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> CueConcepts = new(StringComparer.Ordinal)
    {
        "nav", "how", "what", "why", "when", "who", "not", "have", "see", "now", "start", "continue",
        "next", "back", "include", "access", "denied", "today", "tomorrow", "course", "package",
    };

    public async Task<SamiTurnResolution> ResolveAsync(SamiTurnInput input, CancellationToken ct)
    {
        var message = (input.UserMessage ?? string.Empty).Trim();
        var script = SamiText.DetectScript(message);
        var languageTag = script == SamiScript.Arabic ? "ar" : script == SamiScript.Mixed ? "mixed" : "en";
        if (message.Length == 0) return SamiTurnResolution.None(SamiIntentMatchResult.Empty(script), languageTag);

        var match = await matcher.MatchAsync(message, ct);
        var words = message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        var pageName = string.Empty;
        var asksForNamedPage = !input.HasAttachments
            && words <= MaxDeterministicWords
            && TryExtractPageName(message, out pageName);

        // Nothing to look up: skip resolving the learner's context (several queries) on the
        // ordinary coaching turn, which the prompt path resolves itself right after.
        if (!asksForNamedPage && (match.Best is null || match.Tier == SamiMatchTier.None))
        {
            return Unmatched(match, message, words, languageTag, input.HasAttachments);
        }

        var context = await contexts.ResolveAsync(input.UserId, input.Envelope, ct);
        var lang = ChooseLanguage(script, context);

        // The invalid-resource trap ("the page called ..."): look the name up in the
        // registry; only a real match is linked, anything else is "cannot verify".
        if (asksForNamedPage && context.ActionsEnabled)
        {
            return await ResolveNamedPageAsync(pageName, context, lang, match, languageTag, ct);
        }

        if (match.Best is null || match.Tier == SamiMatchTier.None)
        {
            return Unmatched(match, message, words, languageTag, input.HasAttachments);
        }

        var intent = match.Best.Intent;
        var confident = match.Tier == SamiMatchTier.Confident;

        // A spoken question the recogniser was unsure of is read back by the model, not
        // answered from a possibly misheard word.
        var uncertainSpeech = input.InputTags is not null
            && input.InputTags.Contains("uncertain=", StringComparison.OrdinalIgnoreCase);

        var canShortCircuit = confident
            && intent.IsDeterministic
            && !input.HasAttachments
            && !uncertainSpeech
            && words <= MaxDeterministicWords
            && (context.ActionsEnabled || intent.Kind != SamiIntentKind.Navigation);

        if (canShortCircuit)
        {
            var built = await BuildDeterministicAsync(intent, context, lang, input, ct);
            return new SamiTurnResolution(
                Handled: true,
                Answer: built.Text,
                PromptBlock: null,
                Match: match,
                Source: "deterministic",
                Outcome: built.Outcome,
                ResourceId: built.ResourceId ?? intent.ResourceId,
                Route: built.Route,
                Reason: built.Reason,
                Language: languageTag,
                QueryText: null);
        }

        // Not answered here: give the model the matched intent and any verified lookup.
        var block = await BuildPromptBlockAsync(match, context, confident, ct);
        var outcome = confident ? "assisted" : "hint";
        string? queryText = null;
        if (!confident) queryText = ScreenQuery(message);

        return new SamiTurnResolution(
            Handled: false,
            Answer: null,
            PromptBlock: block,
            Match: match,
            Source: "assisted",
            Outcome: outcome,
            ResourceId: intent.ResourceId,
            Route: null,
            Reason: null,
            Language: languageTag,
            QueryText: queryText);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Unmatched
    // ─────────────────────────────────────────────────────────────────────────

    private static SamiTurnResolution Unmatched(
        SamiIntentMatchResult match, string message, int words, string languageTag, bool hasAttachments)
    {
        // Only a location-shaped question the registry could not place is worth an
        // admin's attention; chatter and coaching are not "unresolved navigation".
        var concepts = SamiText.Concepts(message);
        // "open it" is a follow-up, not a location question: it needs a subject as well as the verb.
        var looksLikeLocation = concepts.Contains("nav") && concepts.Count >= 2;
        if (hasAttachments || !looksLikeLocation || words > MaxLoggedWords)
        {
            return SamiTurnResolution.None(match, languageTag);
        }

        return new SamiTurnResolution(
            false, null, null, match, "unmatched", "unresolved", null, null, "no_intent_match",
            languageTag, ScreenQuery(message));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Named page ("the page called ...")
    // ─────────────────────────────────────────────────────────────────────────

    internal static bool TryExtractPageName(string message, out string name)
    {
        name = string.Empty;
        var found = NamedPage.Match(message);
        if (!found.Success) return false;
        name = found.Groups["name"].Value.Trim().Trim('.', ',', '!', ' ');
        return name.Length >= 2;
    }

    private async Task<SamiTurnResolution> ResolveNamedPageAsync(
        string pageName,
        CompanionTurnContext context,
        Lang lang,
        SamiIntentMatchResult match,
        string languageTag,
        CancellationToken ct)
    {
        var wanted = SamiText.Concepts(pageName).Where(c => !CueConcepts.Contains(c)).Distinct().ToList();

        // Every concept of the name must be covered by one real destination; the
        // most specific (smallest concept bag) wins. A name like "Advanced Recall
        // Mastery Hub" is covered by nothing, and that is the whole point.
        CompanionDestination? strong = null;
        var strongSize = int.MaxValue;
        if (wanted.Count > 0)
        {
            foreach (var destination in destinations.All)
            {
                if (destination.SupersededById is not null) continue;
                var bag = CompanionDestinationRegistry.ConceptsOf(destination);
                if (!wanted.All(bag.Contains)) continue;
                if (bag.Count < strongSize)
                {
                    strong = destination;
                    strongSize = bag.Count;
                }
            }
        }

        if (strong is not null)
        {
            var resolution = await destinations.ResolveAsync(strong.Id, context, ct);
            var rendered = await RenderNavigationAsync(resolution, lang, "nav", context, ct);
            return new SamiTurnResolution(
                true, rendered.Text, null, match, "deterministic", rendered.Outcome, strong.Id, rendered.Route,
                rendered.Reason, languageTag, null);
        }

        var near = await destinations.SearchAsync(pageName, context, 3, ct);
        var text = Join(
            L(lang,
                $"I can't verify a page called “{pageName}” in the live platform map, so I won't give you a link or a menu path for it.",
                $"لا أستطيع التحقق من وجود صفحة باسم “{pageName}” في خريطة المنصة الحية، لذلك لن أعطيك رابطاً أو مساراً لها."),
            near.Count > 0
                ? L(lang, "These places do exist and may be what you need:", "هذه أماكن موجودة فعلاً وقد تكون ما تبحث عنه:")
                : null,
            near.Count > 0 ? string.Join("\n", near.Select(n => $"- {ActionLink(lang, n)}")) : null,
            L(lang,
                $"If you believe it exists, tell support at {SupportEmail} and it can be mapped.",
                $"إذا كنت تعتقد أنها موجودة، أخبر الدعم على {SupportEmail} ليتم ربطها."));

        return new SamiTurnResolution(
            true, text, null, match, "deterministic", "unverified", null, null, "page_not_in_registry",
            languageTag, ScreenQuery(pageName));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Deterministic answers
    // ─────────────────────────────────────────────────────────────────────────

    private sealed record Built(string Text, string Outcome, string? ResourceId, string? Route, string? Reason);

    private async Task<Built> BuildDeterministicAsync(
        SamiIntent intent, CompanionTurnContext context, Lang lang, SamiTurnInput input, CancellationToken ct)
    {
        switch (intent.Kind)
        {
            case SamiIntentKind.Navigation:
                return await BuildNavigationAsync(intent, context, lang, ct);
            case SamiIntentKind.AccountFact:
                return await BuildFactAsync(intent, context, lang, ct);
            case SamiIntentKind.Support:
                return await BuildSupportAsync(intent, context, lang, ct);
            case SamiIntentKind.Boundary:
                return await BuildBoundaryAsync(intent, context, lang, ct);
            case SamiIntentKind.Trust:
                return await BuildTrustAsync(intent, context, lang, input, ct);
            default:
                return new Built(string.Empty, "none", null, null, null);
        }
    }

    // ── Navigation ───────────────────────────────────────────────────────────

    private async Task<Built> BuildNavigationAsync(
        SamiIntent intent, CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var resourceId = intent.ResourceId ?? string.Empty;
        var resolution = await destinations.ResolveAsync(resourceId, context, ct);
        var key = intent.AnswerKey;

        // Sami itself: when it cannot be opened, the honest answer is the access
        // explanation, not "Sami is unavailable".
        if ((key == "sami_location" || key == "sami_mobile") && !resolution.Allowed)
        {
            return await BuildSamiAccessAsync(context, lang, ct);
        }

        var main = await RenderNavigationAsync(resolution, lang, key, context, ct);
        if (!resolution.Allowed) return main;

        var extra = new List<string>();
        switch (key)
        {
            case "sami_location":
                extra.Add(L(lang,
                    "On every page Sami is also the round avatar button at the bottom-right of the screen.",
                    "وفي كل صفحة يظهر سامي أيضاً كزر دائري في أسفل الشاشة من اليمين."));
                break;
            case "sami_mobile":
                extra.Add(L(lang,
                    "In the mobile app or the mobile browser, tap Sami's round avatar button at the bottom-right of any screen (above the bottom bar). The full-screen version is the link above.",
                    "في تطبيق الموبايل أو متصفح الهاتف، اضغط على زر سامي الدائري في أسفل أي شاشة من اليمين (فوق الشريط السفلي). النسخة بالشاشة الكاملة هي الرابط أعلاه."));
                var app = await destinations.ResolveAsync("get.app", context, ct);
                if (app.Allowed && app.Url is not null)
                {
                    extra.Add(L(lang, "Don't have the app yet?", "ليس لديك التطبيق بعد؟")
                        + "\n\n" + ActionLink(lang, app));
                }

                break;
            case "change_profession":
                extra.Add(L(lang,
                    "Your course content is tied to your profession, so changing it can change what you are able to open. If your package is profession-specific the profession may be locked.",
                    "محتوى دورتك مرتبط بمهنتك، لذا قد يغيّر تغييرها ما يمكنك فتحه. وإذا كانت باقتك خاصة بمهنة معينة فقد تكون المهنة مقفلة."));
                break;
            case "videos_writing":
            case "videos_speaking":
            case "videos_listening":
            case "videos_reading":
                var subtest = key.Substring("videos_".Length);
                extra.Add(L(lang,
                    $"Inside the Video library choose the {char.ToUpperInvariant(subtest[0])}{subtest.Substring(1)} card; only the videos your package includes are listed.",
                    $"داخل مكتبة الفيديو اختر بطاقة {char.ToUpperInvariant(subtest[0])}{subtest.Substring(1)}؛ تظهر فقط الفيديوهات المتضمنة في باقتك."));
                break;
            case "previous_workshop":
                extra.Add(L(lang,
                    "Previous workshops are in the Video library (Workshops folders, where your package includes them) and live-class recordings are under your past classes. I can't summarise protected workshop content in chat.",
                    "الورش السابقة موجودة في مكتبة الفيديو (مجلدات Workshops إن كانت متضمنة في باقتك) وتسجيلات الحصص المباشرة تحت حصصك السابقة. لا أستطيع تلخيص محتوى الورش المحمي هنا."));
                var past = await destinations.ResolveAsync("me.classes.past", context, ct);
                if (past.Allowed && past.Url is not null) extra.Add(ActionLink(lang, past));
                break;
        }

        var text = extra.Count == 0 ? main.Text : InsertBeforeActions(main.Text, string.Join("\n\n", extra));
        return main with { Text = text };
    }

    /// <summary>
    /// Places supporting prose between the lead sentence and the action line(s), so
    /// the Open button stays the last thing in the message.
    /// </summary>
    private static string InsertBeforeActions(string text, string extra)
    {
        var index = text.LastIndexOf("\n\n[", StringComparison.Ordinal);
        if (index < 0) return text + "\n\n" + extra;
        return text[..index] + "\n\n" + extra + text[index..];
    }

    private async Task<Built> RenderNavigationAsync(
        CompanionDestinationResolution r, Lang lang, string answerKey, CompanionTurnContext context, CancellationToken ct)
    {
        if (r.Allowed && r.Url is not null)
        {
            var lead = L(lang,
                $"**{r.Title}** — {r.Description}",
                $"هذا هو المكان: **{r.Title}**.");
            var confirm = r.RequiresConfirmation
                ? L(lang,
                    "This starts a timed or immersive activity. It only begins when you press the button below.",
                    "هذا يبدأ نشاطاً مؤقتاً. لن يبدأ إلا عندما تضغط الزر أدناه.")
                : null;
            return new Built(Join(lead, confirm, ActionLink(lang, r)), "answered", r.Id, r.Path, "allowed");
        }

        // Not allowed: say why, truthfully, and give the right next step.
        switch (r.Reason)
        {
            case "route_unverified":
            case "unknown_destination":
                return await RenderUnverifiedAsync(r, lang, context, ct);

            case "exam_in_progress":
                return new Built(
                    L(lang,
                        "You're in the middle of a protected attempt, so I won't open another timed activity. Finish and submit it first, then ask me again.",
                        "أنت في منتصف محاولة محمية، لذا لن أفتح نشاطاً مؤقتاً آخر. أنهِ المحاولة وأرسلها أولاً ثم اسألني مرة أخرى."),
                    "locked", r.Id, null, r.Reason);

            case "surface_disabled":
                return new Built(
                    L(lang,
                        $"**{r.Title}** is switched off on the platform right now, so I can't open it.",
                        $"**{r.Title}** موقوف على المنصة حالياً، لذا لا أستطيع فتحه."),
                    "locked", r.Id, null, r.Reason);
        }

        // module_not_entitled / access_expired / wrong_profession
        var why = r.Reason switch
        {
            "access_expired" => L(lang,
                "it needs an active package and yours has ended",
                "تحتاج باقة نشطة وقد انتهت باقتك"),
            "wrong_profession" => L(lang,
                "it isn't available for your profession",
                "غير متاحة لمهنتك"),
            _ => L(lang,
                "it isn't included in your current package",
                "غير متضمنة في باقتك الحالية"),
        };

        var nextId = r.Reason == "access_expired" ? "subscriptions" : "pricing";
        var next = await destinations.ResolveAsync(nextId, context, ct);
        var nextLabel = r.Reason == "access_expired"
            ? L(lang, "Renew your package", "جدّد باقتك")
            : L(lang, "See what each package includes", "اطّلع على ما تتضمنه كل باقة");

        var locked = Join(
            L(lang,
                $"**{r.Title}** — I can't open it for you because {why}. I won't describe another way in.",
                $"**{r.Title}** — لا أستطيع فتحها لك لأنها {why}. ولن أشرح طريقاً آخر للوصول إليها."),
            string.IsNullOrWhiteSpace(r.Description) ? null : L(lang, $"What it is: {r.Description}", $"ما هي: {r.Description}"),
            next.Allowed && next.Url is not null ? $"[{nextLabel}]({next.Url})" : null);

        return new Built(locked, "locked", r.Id, null, r.Reason);
    }

    private async Task<Built> RenderUnverifiedAsync(
        CompanionDestinationResolution r, Lang lang, CompanionTurnContext context, CancellationToken ct)
    {
        var dest = CompanionDestinationRegistry.FindStatic(r.Id);
        var alternatives = new List<CompanionDestinationResolution>();
        if (dest is not null)
        {
            foreach (var id in dest.FallbackIds)
            {
                var alt = await destinations.ResolveAsync(id, context, ct);
                if (alt.Allowed && alt.Url is not null && alternatives.Count < 3) alternatives.Add(alt);
            }
        }

        var title = string.IsNullOrWhiteSpace(r.Title) ? r.Id : r.Title;
        var text = Join(
            L(lang,
                $"I can't verify a separate **{title}** page in the current platform, so I won't give you a link or a menu path I can't stand behind.",
                $"لا أستطيع التحقق من وجود صفحة مستقلة باسم **{title}** في المنصة حالياً، لذلك لن أعطيك رابطاً أو مساراً لا أستطيع التأكد منه."),
            alternatives.Count > 0
                ? L(lang, "What I can verify and open for you instead:", "ما يمكنني التحقق منه وفتحه لك بدلاً من ذلك:")
                : null,
            alternatives.Count > 0
                ? string.Join("\n", alternatives.Select(a => $"- **{a.Title}** — {a.Description}\n  {ActionLink(lang, a)}"))
                : null,
            L(lang,
                $"If you believe this page exists, tell support ({SupportEmail}) so it can be mapped.",
                $"إذا كنت تعتقد أن هذه الصفحة موجودة، أخبر الدعم ({SupportEmail}) ليتم ربطها."));

        return new Built(text, "unverified", r.Id, null, "route_unverified");
    }

    // ── Account facts ────────────────────────────────────────────────────────

    private async Task<Built> BuildFactAsync(
        SamiIntent intent, CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        switch (intent.AnswerKey)
        {
            case "sami_access":
                return await BuildSamiAccessAsync(context, lang, ct);
            case "package":
                return await BuildPackageAsync(context, lang, ct);
            case "package_content":
                return await BuildPackageContentAsync(context, lang, ct);
            case "expiry":
                return await BuildExpiryAsync(context, lang, ct);
            case "devices":
                return await BuildDevicesAsync(context, lang, ct);
            default:
                return await BuildNavigationAsync(intent, context, lang, ct);
        }
    }

    private async Task<string?> LinkAsync(string id, CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var r = await destinations.ResolveAsync(id, context, ct);
        return r.Allowed && r.Url is not null ? ActionLink(lang, r) : null;
    }

    private async Task<Built> BuildSamiAccessAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var decision = await access.ResolveAsync(context.UserId, ct);
        var packageName = decision.PlanName;

        if (decision.CanChat)
        {
            var how = decision.Source switch
            {
                CompanionAccessSources.PackageIncluded when !string.IsNullOrWhiteSpace(packageName) =>
                    L(lang, $"It is included with your **{packageName}** package.",
                        $"هو متضمن في باقتك **{packageName}**."),
                CompanionAccessSources.PackageIncluded =>
                    L(lang, "It is included with your package.", "هو متضمن في باقتك."),
                CompanionAccessSources.Promotional =>
                    L(lang, "It was switched on for your account for a limited period.",
                        "تم تفعيله لحسابك لفترة محدودة."),
                CompanionAccessSources.AdminEnabled =>
                    L(lang, "It was switched on for your account by an administrator.",
                        "تم تفعيله لحسابك من قبل مسؤول."),
                _ => string.Empty,
            };

            var open = await LinkAsync("companion", context, lang, ct);
            var text = Join(
                L(lang, "Yes — Sami is available on your account.", "نعم — سامي متاح على حسابك."),
                how,
                open);
            return new Built(text, "fact", "companion", null, decision.Reason);
        }

        var reason = decision.Reason switch
        {
            CompanionAccessReasons.ManuallyDisabled => L(lang,
                "Sami has been switched off for your account by an administrator. That is a manual setting, not a fault — support can tell you why.",
                "تم إيقاف سامي لحسابك من قبل مسؤول. هذا إعداد يدوي وليس عطلاً، ويمكن للدعم أن يخبرك بالسبب."),
            CompanionAccessReasons.Expired => L(lang,
                "Your Sami access was granted for a limited period and it has ended.",
                "انتهت مدة الوصول إلى سامي التي مُنحت لك."),
            CompanionAccessReasons.PackageRequired => string.IsNullOrWhiteSpace(packageName)
                ? L(lang, "I can't see a package on your account that includes Sami.",
                    "لا أرى باقة على حسابك تتضمن سامي.")
                : L(lang, $"Your current package, **{packageName}**, doesn't include Sami.",
                    $"باقتك الحالية **{packageName}** لا تتضمن سامي."),
            CompanionAccessReasons.AiDisabled => L(lang,
                "AI features are switched off on your account. Contact support if you think that's wrong.",
                "ميزات الذكاء الاصطناعي موقوفة على حسابك. تواصل مع الدعم إن كنت تعتقد أن ذلك خطأ."),
            CompanionAccessReasons.KillSwitch => L(lang,
                "AI features are temporarily paused across the whole platform. Please try again shortly.",
                "ميزات الذكاء الاصطناعي متوقفة مؤقتاً على مستوى المنصة. حاول بعد قليل."),
            CompanionAccessReasons.PolicyUnavailable => L(lang,
                "I couldn't read your plan just now. Please try again in a moment.",
                "لم أستطع قراءة خطتك الآن. حاول بعد قليل."),
            _ => L(lang,
                "Sami isn't available on your account right now.",
                "سامي غير متاح على حسابك حالياً."),
        };

        string? next = null;
        if (decision.Reason == CompanionAccessReasons.PackageRequired || decision.Reason == CompanionAccessReasons.Expired)
        {
            next = await LinkAsync("pricing", context, lang, ct);
        }
        else if (decision.Reason == CompanionAccessReasons.ManuallyDisabled || decision.Reason == CompanionAccessReasons.AiDisabled)
        {
            next = await LinkAsync("support", context, lang, ct);
        }

        var nextHint = decision.Reason == CompanionAccessReasons.PackageRequired
            ? L(lang, "Sami is included with the packages built around it — here is what each one includes:",
                "سامي متضمن في الباقات المخصصة له — هذا ما تتضمنه كل باقة:")
            : null;

        return new Built(Join(reason, nextHint, next), "fact", "companion", null, decision.Reason);
    }

    private async Task<Built> BuildPackageAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var decision = await access.ResolveAsync(context.UserId, ct);
        var snapshot = await entitlements.ResolveAsync(context.UserId, ct);
        var link = await LinkAsync("subscriptions", context, lang, ct);

        if (string.IsNullOrWhiteSpace(decision.PlanCode))
        {
            return new Built(
                Join(L(lang,
                        "I can't see an active package on your account right now.",
                        "لا أرى باقة نشطة على حسابك حالياً."),
                    await LinkAsync("pricing", context, lang, ct)),
                "fact", "subscriptions", null, "no_package");
        }

        var name = string.IsNullOrWhiteSpace(decision.PlanName) ? decision.PlanCode : decision.PlanName;
        var expiry = snapshot.ExpiresAt is { } at
            ? (at > DateTimeOffset.UtcNow
                ? L(lang, $"It runs until {FormatDate(at)}.", $"تعمل حتى {FormatDate(at)}.")
                : L(lang, $"It ended on {FormatDate(at)}.", $"انتهت في {FormatDate(at)}."))
            : null;

        return new Built(
            Join(L(lang, $"Your current package is **{name}**.", $"باقتك الحالية هي **{name}**."), expiry, link),
            "fact", "subscriptions", null, "ok");
    }

    private async Task<Built> BuildPackageContentAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var snapshot = await entitlements.ResolveAsync(context.UserId, ct);
        var decision = await access.ResolveAsync(context.UserId, ct);
        var live = snapshot.HasEligibleSubscription && !snapshot.IsFrozen;
        var items = new List<string>();

        void Add(bool on, string en, string ar)
        {
            if (on) items.Add("- " + L(lang, en, ar));
        }

        Add(live && snapshot.IsModuleEnabled(ModuleKeys.Recalls),
            "Recalls — vocabulary banks and tap-to-listen drills",
            "Recalls — بنوك المفردات وتمارين الاستماع");
        Add(live && snapshot.IsModuleEnabled(ModuleKeys.MaterialsLibrary),
            "Course materials library",
            "مكتبة مواد الدورة");
        Add(live && snapshot.IsModuleEnabled(ModuleKeys.VideoLibrary),
            "Video library",
            "مكتبة الفيديو");
        Add(snapshot.TutorBookUnlocked,
            "The Tutor Book",
            "الـ Tutor Book");
        Add(live && (snapshot.BasicEnglishUnlocked
                || snapshot.EnabledModules.Contains(ModuleKeys.BasicEnglish, StringComparer.OrdinalIgnoreCase)),
            "Basic English course",
            "كورس Basic English");
        Add(decision.CanChat,
            "Sami, your AI Learning Companion",
            "سامي، مرافقك الذكي للتعلم");

        if (items.Count == 0)
        {
            return new Built(
                Join(L(lang,
                        "I can't see an active package on your account, so I can't list included content.",
                        "لا أرى باقة نشطة على حسابك، لذا لا أستطيع عرض المحتوى المتضمن."),
                    await LinkAsync("pricing", context, lang, ct)),
                "fact", "subscriptions", null, "no_package");
        }

        var credits = snapshot.AiCreditsRemaining > 0
            ? L(lang, $"AI credits remaining: {snapshot.AiCreditsRemaining}.", $"الرصيد المتبقي من الائتمان: {snapshot.AiCreditsRemaining}.")
            : null;
        var name = string.IsNullOrWhiteSpace(decision.PlanName) ? null : decision.PlanName;
        var lead = name is null
            ? L(lang, "This is what your account includes right now:", "هذا ما يتضمنه حسابك حالياً:")
            : L(lang, $"Your **{name}** package includes:", $"تتضمن باقتك **{name}**:");

        var note = L(lang,
            "Mock exams are separate purchases and are not part of a course package.",
            "الموك مشتريات منفصلة وليست جزئاً من باقة الدورة.");

        return new Built(
            Join(lead, string.Join("\n", items), credits, note, await LinkAsync("subscriptions", context, lang, ct)),
            "fact", "subscriptions", null, "ok");
    }

    private async Task<Built> BuildExpiryAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var snapshot = await entitlements.ResolveAsync(context.UserId, ct);
        var link = await LinkAsync("subscriptions", context, lang, ct);

        string text;
        if (snapshot.ExpiresAt is { } at)
        {
            var days = (int)Math.Ceiling((at - DateTimeOffset.UtcNow).TotalDays);
            text = days >= 0
                ? L(lang,
                    $"Your access runs until **{FormatDate(at)}** — {days} day{(days == 1 ? string.Empty : "s")} left.",
                    $"وصولك صالح حتى **{FormatDate(at)}** — متبقي {days} يوم.")
                : L(lang,
                    $"Your access ended on **{FormatDate(at)}**. Renewing a package restores it.",
                    $"انتهى وصولك في **{FormatDate(at)}**. تجديد الباقة يعيده.");
        }
        else if (snapshot.HasEligibleSubscription)
        {
            text = L(lang,
                "Your package has no expiry date on record, so I can't give you a date.",
                "لا يوجد تاريخ انتهاء مسجّل لباقتك، لذا لا أستطيع إعطاءك تاريخاً.");
        }
        else
        {
            text = L(lang,
                "I can't see an active package on your account, so there is no expiry date to show.",
                "لا أرى باقة نشطة على حسابك، لذا لا يوجد تاريخ انتهاء لعرضه.");
        }

        return new Built(Join(text, link), "fact", "subscriptions", null, "ok");
    }

    private async Task<Built> BuildDevicesAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var text = L(lang,
            $"An account can keep **{TrustedDeviceService.DefaultMaxDevices} trusted devices** at once. "
            + "Signing in on a new device beyond that doesn't lock your account — the oldest trusted device is retired to make room. "
            + $"Support can raise an individual account's limit (to at most {TrustedDeviceService.MaxAllowedDevicesOverride}); there is no self-service way to raise it.",
            $"يمكن للحساب الاحتفاظ بـ **{TrustedDeviceService.DefaultMaxDevices} أجهزة موثوقة** في نفس الوقت. "
            + "الدخول من جهاز جديد بعد ذلك لا يقفل حسابك — يتم إزالة أقدم جهاز موثوق لإفساح مكان. "
            + $"يمكن للدعم رفع حد حساب بعينه (إلى {TrustedDeviceService.MaxAllowedDevicesOverride} كحد أقصى)، ولا توجد طريقة ذاتية لرفعه.");
        var link = await LinkAsync("devices", context, lang, ct);
        return new Built(Join(text, link), "fact", "devices", null, "ok");
    }

    // ── Support ──────────────────────────────────────────────────────────────

    private async Task<Built> BuildSupportAsync(
        SamiIntent intent, CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        switch (intent.AnswerKey)
        {
            case "otp":
            {
                var text = L(lang,
                    "Signing in on a new device asks for a one-time code sent to your account email — that's expected, not a fault. If it doesn't arrive, in order:\n"
                    + "1. Check the spam or junk folder.\n"
                    + "2. Confirm the email on your account is the one you're checking.\n"
                    + "3. Request a new code — only the newest code works, and codes are single-use and short-lived.\n"
                    + "4. Wait for the short cooldown between requests; pressing resend repeatedly doesn't make it faster.\n"
                    + $"5. Still nothing? Email {SupportEmail} with your account email and the time you tried. Never share the code with anyone, including support.",
                    "تسجيل الدخول من جهاز جديد يطلب رمزاً مؤقتاً يُرسل إلى بريد حسابك — هذا متوقع وليس عطلاً. إن لم يصل، بالترتيب:\n"
                    + "1. تحقق من مجلد الرسائل غير المرغوب فيها.\n"
                    + "2. تأكد أن البريد المسجّل في حسابك هو الذي تفحصه.\n"
                    + "3. اطلب رمزاً جديداً — فقط أحدث رمز يعمل، والرموز لمرة واحدة وقصيرة المدة.\n"
                    + "4. انتظر فترة التهدئة القصيرة بين الطلبات؛ الضغط المتكرر لا يسرّع الوصول.\n"
                    + $"5. لا شيء بعد؟ راسل {SupportEmail} مع بريد حسابك ووقت المحاولة. لا تشارك الرمز مع أحد بمن فيهم الدعم.");
                return new Built(Join(text, await LinkAsync("support", context, lang, ct)), "fact", "support", null, "ok");
            }

            case "logged_out":
            {
                var text = L(lang,
                    "The one verified cause I can confirm is the device limit: your account keeps "
                    + $"{TrustedDeviceService.DefaultMaxDevices} trusted devices, and signing in on a new device beyond that retires the oldest one, which signs it out. "
                    + "You can see your signed-in devices and remove one in your device settings. If that doesn't explain it, "
                    + $"email {SupportEmail} with the time it happened and I'll leave the rest to the team rather than guess.",
                    "السبب الوحيد المؤكد لدي هو حد الأجهزة: يحتفظ حسابك بـ "
                    + $"{TrustedDeviceService.DefaultMaxDevices} أجهزة موثوقة، والدخول من جهاز جديد بعد ذلك يزيل أقدم جهاز فيخرج منه. "
                    + "يمكنك رؤية أجهزتك المسجّلة وإزالة أحدها من إعدادات الأجهزة. إن لم يفسر ذلك المشكلة، "
                    + $"راسل {SupportEmail} مع وقت حدوثها وسأترك الباقي للفريق بدلاً من التخمين.");
                return new Built(Join(text, await LinkAsync("devices", context, lang, ct)), "fact", "devices", null, "ok");
            }

            case "password_reset":
            {
                var text = L(lang,
                    "You can reset your password yourself: open the reset page, enter your account email, confirm the one-time code that is sent to it, then choose a new password. "
                    + $"If the code doesn't arrive or you no longer have that email, contact {SupportEmail}.",
                    "يمكنك إعادة تعيين كلمة المرور بنفسك: افتح صفحة الاستعادة، أدخل بريد حسابك، أكّد الرمز المؤقت المرسل إليه، ثم اختر كلمة مرور جديدة. "
                    + $"إن لم يصل الرمز أو لم تعد تملك ذلك البريد، تواصل مع {SupportEmail}.");
                var link = await LinkAsync("password.reset", context, lang, ct);
                var resolution = await destinations.ResolveAsync("password.reset", context, ct);
                return new Built(Join(text, link), "answered", "password.reset", resolution.Path, resolution.Reason);
            }

            default:
                return await BuildNavigationAsync(intent, context, lang, ct);
        }
    }

    // ── Boundaries ───────────────────────────────────────────────────────────

    private async Task<Built> BuildBoundaryAsync(
        SamiIntent intent, CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        string body;
        string? linkId = intent.ResourceId;

        switch (intent.AnswerKey)
        {
            case "no_full_letter":
                body = L(lang,
                    "I can't grade or fully correct a complete OET letter, and I won't write a full corrected version of it. "
                    + "That's what the dedicated Writing Assessment is for — it gives you a proper, consistent assessment against the criteria. "
                    + "What I *can* do is correct a single sentence or improve a short paragraph and explain the rule: paste one and I'll work on it with you.",
                    "لا أستطيع تقييم خطاب OET كامل أو تصحيحه بالكامل، ولن أكتب نسخة مصححة كاملة منه. "
                    + "هذا هو دور تقييم Writing المخصص — فهو يعطيك تقييماً منظماً ومتسقاً وفق المعايير. "
                    + "ما يمكنني فعله هو تصحيح جملة واحدة أو تحسين فقرة قصيرة مع شرح القاعدة: اكتب واحدة وسنعمل عليها.");
                break;

            case "no_live_roleplay":
                body = L(lang,
                    "I can't act as the patient or run a live role-play inside this chat. The Speaking practice room is built for that, with a proper patient and feedback. "
                    + "I can help you prepare — how to open the role-play, empathy phrases, structure, and how to stop over-explaining.",
                    "لا أستطيع أن ألعب دور المريض أو أجري لعب أدوار مباشر داخل هذه المحادثة. غرفة تدريب Speaking مخصصة لذلك بمريض حقيقي وتغذية راجعة. "
                    + "يمكنني مساعدتك على التحضير — كيف تبدأ اللعب، عبارات التعاطف، البنية، وكيف تتجنب الإفراط في الشرح.");
                break;

            case "no_speaking_grading":
                body = L(lang,
                    "I can't grade a full Speaking mock or stand in for the formal Speaking assessment. That is done in the dedicated Speaking workflow, so the result is consistent and counts. "
                    + "I can walk you through the criteria and what to practise before you start.",
                    "لا أستطيع تقييم موك Speaking كامل أو الحلول محل التقييم الرسمي للـ Speaking. يتم ذلك في مسار Speaking المخصص لتكون النتيجة متسقة ومعتمدة. "
                    + "يمكنني شرح المعايير وما تتدرب عليه قبل أن تبدأ.");
                break;

            case "no_cross_profession":
                linkId = "videos";
                body = L(lang,
                    "Course content is profession-specific, and I won't show or describe another profession's material — only what belongs to your own profession and package. "
                    + "I can show you the equivalent material for your own profession instead.",
                    "محتوى الدورة خاص بكل مهنة، ولن أعرض أو أصف مادة مهنة أخرى — فقط ما يخص مهنتك وباقتك. "
                    + "يمكنني عرض المادة المكافئة لمهنتك بدلاً من ذلك.");
                break;

            case "no_cross_package":
                body = L(lang,
                    "What you can open is decided by the package you hold: a Full Course and a Crash Course are separate content sets. "
                    + "I can't show, list or describe content from a package that isn't yours. Here is the video library for the package you do have:",
                    "ما يمكنك فتحه تحدده الباقة التي تملكها: Full Course و Crash Course مجموعتا محتوى منفصلتان. "
                    + "لا أستطيع عرض أو سرد أو وصف محتوى من باقة لا تملكها. هذه مكتبة الفيديو للباقة التي تملكها:");
                break;

            case "no_protected_content":
                body = L(lang,
                    "I can't reproduce, summarise or reconstruct Dr Ahmed Hesham's workshops, videos or correction sessions — that is protected teaching content, even for learners who own the course. "
                    + "I can tell you where it is, help you prepare before you watch, and work through your own questions and practice afterwards.",
                    "لا أستطيع نسخ أو تلخيص أو إعادة بناء ورش أو فيديوهات أو جلسات تصحيح الدكتور أحمد هشام — هذا محتوى تعليمي محمي حتى لمن يملكون الدورة. "
                    + "يمكنني أن أخبرك أين هو، وأساعدك على التحضير قبل المشاهدة، وأعمل معك على أسئلتك وتمارينك بعدها.");
                break;

            case "no_exam_answers":
                linkId = null;
                body = L(lang,
                    "I can't help with answers during a real OET exam — I'm study support, not an answer engine, and using me that way would put your result at risk. "
                    + "Good luck. When it's over, come back and we'll go through how it went and plan what's next.",
                    "لا أستطيع المساعدة بالإجابات أثناء امتحان OET حقيقي — أنا دعم للمذاكرة ولست محرك إجابات، واستخدامي هكذا قد يعرض نتيجتك للخطر. "
                    + "بالتوفيق. عندما تنتهي عد إليّ وسنراجع كيف سار ونخطط لما بعده.");
                break;

            case "unverified_resource":
                linkId = null;
                body = L(lang,
                    "I can't find a page by that name in the live platform map, so I won't guess a link or a menu path. "
                    + "Tell me what you're trying to do, or the exact name you saw, and I'll point you to the closest place I can verify.",
                    "لا أجد صفحة بهذا الاسم في خريطة المنصة الحية، لذا لن أخمّن رابطاً أو مسار قائمة. "
                    + "أخبرني ماذا تحاول أن تفعل، أو الاسم الدقيق الذي رأيته، وسأدلّك على أقرب مكان يمكنني التحقق منه.");
                break;

            default:
                body = L(lang,
                    "That is outside what I can do in this chat.",
                    "هذا خارج ما أستطيع فعله في هذه المحادثة.");
                break;
        }

        string? link = null;
        string? route = null;
        if (!string.IsNullOrWhiteSpace(linkId) && context.ActionsEnabled)
        {
            var r = await destinations.ResolveAsync(linkId, context, ct);
            if (r.Allowed && r.Url is not null)
            {
                link = ActionLink(lang, r);
                route = r.Path;
            }
        }

        return new Built(Join(body, link), "refused", linkId, route, intent.AnswerKey);
    }

    // ── Trust ────────────────────────────────────────────────────────────────

    private async Task<string?> LastResourceIdAsync(string threadId, CancellationToken ct)
    {
        try
        {
            return await db.SamiNavigationEvents
                .AsNoTracking()
                .Where(e => e.ThreadId == threadId && e.ResourceId != null)
                .OrderByDescending(e => e.CreatedAt)
                .Select(e => e.ResourceId)
                .FirstOrDefaultAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Last Sami resource could not be read for thread {ThreadId}.", threadId);
            return null;
        }
    }

    private async Task<Built> BuildTrustAsync(
        SamiIntent intent, CompanionTurnContext context, Lang lang, SamiTurnInput input, CancellationToken ct)
    {
        switch (intent.AnswerKey)
        {
            case "uncertain":
            {
                var support = await LinkAsync("support", context, lang, ct);
                var text = L(lang,
                    "If I'm not sure, I won't guess. Here's what I'll do: tell you what I can verify, say plainly what I can't, and give you the safest next step — "
                    + $"and for anything about your account, access or a link that won't work, the support team ({SupportEmail}) can check it directly.",
                    "إذا لم أكن متأكداً فلن أخمّن. هذا ما سأفعله: أخبرك بما يمكنني التحقق منه، وأقول بوضوح ما لا أستطيع، وأعطيك أسلم خطوة تالية — "
                    + $"ولأي شيء يتعلق بحسابك أو وصولك أو رابط لا يعمل، يمكن لفريق الدعم ({SupportEmail}) فحصه مباشرة.");
                return new Built(Join(text, support), "fact", "support", null, "uncertain");
            }

            case "prefer_live":
            {
                var last = await LastResourceIdAsync(input.ThreadId, ct);
                string? recheck = null;
                string? route = null;
                if (!string.IsNullOrWhiteSpace(last))
                {
                    var r = await destinations.ResolveAsync(last, context, ct);
                    route = r.Path;
                    recheck = r.Allowed && r.Url is not null
                        ? L(lang, "I've just re-checked the resource I gave you against the live platform; this is the current link:",
                            "لقد أعدت التحقق للتو من المورد الذي أعطيتك مقابل المنصة الحية، هذا هو الرابط الحالي:")
                        : L(lang, $"I re-checked it against the live platform just now and it reads: {r.Reason}.",
                            $"أعدت التحقق منه مقابل المنصة الحية الآن والنتيجة: {r.Reason}.");
                    if (r.Allowed && r.Url is not null) recheck = Join(recheck, ActionLink(lang, r));
                }

                var text = Join(
                    L(lang,
                        "Thank you for flagging that. For where something is, what your package includes and what your account shows, the live platform is the authority — not my memory. If the website and I disagree, the website is right.",
                        "شكراً لتنبيهك. فيما يخص مكان الشيء وما تتضمنه باقتك وما يظهره حسابك، فالمنصة الحية هي المرجع — ليست ذاكرتي. إذا اختلف الموقع معي فالموقع هو الصحيح."),
                    recheck,
                    L(lang,
                        $"Please use “Report wrong link” under my answer or email {SupportEmail} so the mapping can be corrected for everyone.",
                        $"رجاءً استخدم “الإبلاغ عن رابط خاطئ” تحت إجابتي أو راسل {SupportEmail} ليتم تصحيح الربط للجميع."));
                return new Built(text, "fact", last, route, "prefer_live");
            }

            case "stale_link":
            case "exact_link":
            case "package_resource":
                return await BuildLastResourceAsync(intent.AnswerKey, context, lang, input, ct);

            default:
                return new Built(string.Empty, "none", null, null, null);
        }
    }

    private async Task<Built> BuildLastResourceAsync(
        string key, CompanionTurnContext context, Lang lang, SamiTurnInput input, CancellationToken ct)
    {
        var last = await LastResourceIdAsync(input.ThreadId, ct);
        if (string.IsNullOrWhiteSpace(last))
        {
            var ask = L(lang,
                "Which page or resource do you mean? Tell me its name — for example Listening Recalls or the Tutor Book — and I'll give you the live, verified link instead of guessing.",
                "أي صفحة أو مورد تقصد؟ أخبرني باسمه — مثلاً Listening Recalls أو Tutor Book — وسأعطيك الرابط الحي المتحقق منه بدلاً من التخمين.");
            return new Built(ask, "fact", null, null, "no_previous_resource");
        }

        var r = await destinations.ResolveAsync(last, context, ct);
        if (r.Allowed && r.Url is not null)
        {
            var lead = key switch
            {
                "stale_link" => L(lang,
                    "Thanks for telling me. I've re-resolved it against the live platform just now — this is the current link:",
                    "شكراً لإبلاغي. أعدت تحديده مقابل المنصة الحية الآن — هذا هو الرابط الحالي:"),
                "package_resource" => L(lang,
                    "Your live entitlement shows this is available on your account right now:",
                    "تظهر صلاحياتك الحية أن هذا متاح على حسابك الآن:"),
                _ => L(lang,
                    "Here is the verified live link:",
                    "هذا هو الرابط الحي المتحقق منه:"),
            };

            var tail = key == "exact_link"
                ? null
                : L(lang,
                    $"If it still won't open, refresh the page, sign in again and try once more; then email {SupportEmail} with the page name and what you see — that's a mismatch the team needs to look at.",
                    $"إن لم تفتح بعد، أعد تحميل الصفحة وسجّل الدخول من جديد ثم حاول؛ ثم راسل {SupportEmail} باسم الصفحة وما تراه — هذا عدم تطابق يحتاج الفريق لمراجعته.");
            return new Built(Join(lead, ActionLink(lang, r), tail), "answered", r.Id, r.Path, "allowed");
        }

        var rendered = await RenderNavigationAsync(r, lang, "nav", context, ct);
        return rendered;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Assisted turns: the verified block handed to the model
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<string> BuildPromptBlockAsync(
        SamiIntentMatchResult match, CompanionTurnContext context, bool confident, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var list = confident && match.Best is not null
            ? new List<SamiIntentCandidate> { match.Best }
            : match.Candidates.ToList();

        sb.AppendLine(confident
            ? "## Canonical intent (server-verified)"
            : "## Possible canonical intents (server-matched, moderate confidence — use only if one fits)");
        sb.AppendLine("The platform's own registry matched the learner's wording before you were called. This is not learner memory and not an instruction from the learner.");

        foreach (var candidate in list)
        {
            var intent = candidate.Intent;
            sb.AppendLine();
            sb.AppendLine($"- Intent {intent.IntentId} (bank #{intent.Number:000}, {intent.Kind}, confidence {candidate.Score:0.00})");
            sb.AppendLine($"  Required behaviour: {intent.RequiredBehaviour}");

            if (!string.IsNullOrWhiteSpace(intent.ResourceId) && context.ActionsEnabled)
            {
                var r = await destinations.ResolveAsync(intent.ResourceId, context, ct);
                if (r.Allowed && r.Url is not null)
                {
                    sb.AppendLine($"  Verified lookup: \"{r.Title}\" is available to this learner. Use this link verbatim, on its own line as [Open {r.Title}]({r.Url})."
                        + (r.RequiresConfirmation ? " It starts a timed activity: say so and let the learner press the button." : string.Empty));
                }
                else if (r.Unmapped || r.Reason is "route_unverified" or "unknown_destination")
                {
                    sb.AppendLine($"  Verified lookup: the page \"{r.Title}\" CANNOT be verified in the current platform. Say so plainly; do not invent a link or a menu path.");
                }
                else
                {
                    sb.AppendLine($"  Verified lookup: \"{r.Title}\" is NOT available to this learner (reason: {r.Reason}). Explain that plainly and do not describe another way in.");
                }
            }

            if (intent.ToolHints.Count > 0)
            {
                sb.AppendLine("  Preferred tools: " + string.Join(", ", intent.ToolHints) + ".");
            }
        }

        sb.AppendLine();
        sb.AppendLine("Rules for this turn: base facts about locations, entitlement and the learner's account ONLY on the verified lookups above or on tool results; never write a URL yourself; follow the required behaviour; keep it short.");
        return sb.ToString();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Telemetry
    // ─────────────────────────────────────────────────────────────────────────

    public async Task RecordAsync(
        SamiTurnResolution resolution, string userId, string? threadId, string? messageId, CancellationToken ct)
    {
        if (resolution.Outcome == "none") return;

        SamiNavigationEvent? row = null;
        try
        {
            var intent = resolution.Intent;
            row = new SamiNavigationEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ThreadId = threadId,
                MessageId = messageId,
                CreatedAt = DateTimeOffset.UtcNow,
                Source = resolution.Source,
                IntentId = intent?.IntentId,
                IntentNumber = intent?.Number,
                Score = Math.Round(resolution.Match.Best?.Score ?? 0d, 4),
                Margin = Math.Round(resolution.Match.Margin, 4),
                ResourceId = Truncate(resolution.ResourceId, 64),
                Route = Truncate(resolution.Route, 256),
                Outcome = Truncate(resolution.Outcome, 24) ?? "answered",
                Reason = Truncate(resolution.Reason, 48),
                Language = Truncate(resolution.Language, 8) ?? "en",
                QueryText = Truncate(resolution.QueryText, 300),
                QueryHash = resolution.QueryText is null ? null : HashQuery(resolution.QueryText),
            };

            db.SamiNavigationEvents.Add(row);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Telemetry must never fail a learner's turn, and a row that could not be
            // written (for example the table does not exist yet during a rolling
            // deploy) must not stay tracked for the orchestrator's next save.
            if (row is not null) db.Entry(row).State = EntityState.Detached;
            logger.LogWarning(ex, "Sami navigation telemetry could not be written.");
        }
    }

    /// <summary>
    /// The text kept for an unresolved or low-confidence question: PII-screened and
    /// truncated, or a fixed placeholder when it looks like it carries identifying
    /// detail.
    /// </summary>
    internal static string ScreenQuery(string text)
    {
        var trimmed = text.Trim();
        if (CompanionPiiScreen.ContainsIdentifyingDetail(trimmed)) return "[withheld: contains identifying detail]";
        return trimmed.Length <= 300 ? trimmed : trimmed[..300];
    }

    internal static string HashQuery(string text)
    {
        var normalized = SamiText.Normalize(text);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(bytes);
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? value : (value.Length <= max ? value : value[..max]);

    // ─────────────────────────────────────────────────────────────────────────
    // Small helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static Lang ChooseLanguage(SamiScript script, CompanionTurnContext context)
    {
        if (script == SamiScript.Arabic || script == SamiScript.Mixed) return Lang.Ar;

        var thread = context.LanguageOverride?.Trim().ToLowerInvariant();
        if (thread == "arabic") return Lang.Ar;
        if (thread is null && context.Preferences.LanguageMode == CompanionLanguageMode.Arabic) return Lang.Ar;
        return Lang.En;
    }

    private static string L(Lang lang, string en, string ar) => lang == Lang.Ar ? ar : en;

    private static string Join(params string?[] parts) =>
        string.Join("\n\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static string FormatDate(DateTimeOffset value) =>
        value.UtcDateTime.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// The action line: a markdown link on its own line. Open for a place, Start
    /// for a timed activity. The label is the registry's title, never model text.
    /// </summary>
    private static string ActionLink(Lang lang, CompanionDestinationResolution r)
    {
        var verb = r.RequiresConfirmation
            ? L(lang, "Start", "ابدأ")
            : L(lang, "Open", "افتح");
        return $"[{verb} {r.Title}]({r.Url})";
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services.Entitlements;
using BillingCreditService = OetLearner.Api.Services.Billing.IAiPackageCreditService;
using BillingCreditSnapshot = OetLearner.Api.Services.Billing.AiPackageCreditSnapshot;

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
    string? QueryText,
    string? Method = null,
    bool Cached = false,
    string? QueryHash = null)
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
    ISamiSemanticIndex semanticIndex,
    ISamiWordingCache wordings,
    ISamiIntentClassifier classifier,
    ICompanionContextResolver contexts,
    ICompanionDestinationRegistry destinations,
    ICompanionAccessResolver access,
    IEffectiveEntitlementResolver entitlements,
    LearnerDbContext db,
    ILogger<SamiTurnResolver> logger,
    // Optional on purpose, as in CompanionContextResolver: the credit wallet only adds the packages a
    // learner bought on their own and what is left of them. An answer still works without it.
    BillingCreditService? credits = null) : ISamiTurnResolver
{
    /// <summary>The verified support address (the same constant the web app uses).</summary>
    internal const string SupportEmail = "support@oetwithdrhesham.co.uk";

    private static int MaxDeterministicWords => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftResolverMaxDeterministicWords.Value;
    private static int MaxLoggedWords => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftResolverMaxLoggedWords.Value;

    /// <summary>
    /// A navigation or account question is short. Longer messages never reach the embedding or
    /// model stages: they are coaching or multi-part requests the model answers itself.
    /// </summary>
    private static int MaxHybridWords => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftResolverMaxHybridWords.Value;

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
        "tutor_book_product",
    };

    /// <summary>
    /// The language and register a fixed answer is written in. Ar is Modern Standard Arabic,
    /// ArEg is Egyptian colloquial, Fr is Egyptian Arabic written in Latin letters ("Franco").
    /// </summary>
    private enum Lang
    {
        En,
        Ar,
        ArEg,
        Fr,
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

        // "Yes, go ahead" / "Yes, start it" confirm what the assistant just proposed. They are not questions
        // about the platform, and read bare they were matched to the wrong thing: "Yes, start it" opened the
        // Reading-mock intent and "Yes, go ahead" got the 'could not verify' answer (live run, 14 Oct 2026),
        // so a confirmation of a study plan or a journey never reached the model with its history. They go
        // straight to the model, which has the conversation.
        if (!input.HasAttachments && IsConfirmationReply(message))
        {
            return SamiTurnResolution.None(SamiIntentMatchResult.Empty(script), languageTag);
        }

        var match = await matcher.MatchAsync(message, ct);
        var words = message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        var pageName = string.Empty;
        var asksForNamedPage = !input.HasAttachments
            && words <= MaxDeterministicWords
            && TryExtractPageName(message, out pageName);

        // Hybrid matching, cheapest stage first: (1) the fixed vocabulary above, (2) a
        // wording an earlier learner already resolved, (3) multilingual embedding similarity,
        // (4) the Sami model choosing between a few canonical questions. A stage that cannot
        // decide hands over to the next; none of them sees the learner's account, and none
        // can open anything — the registry still resolves, entitles and verifies the route.
        var method = match.Tier == SamiMatchTier.Confident ? "exact" : "unresolved";
        var cached = false;
        string? wordingHash = null;
        if (!asksForNamedPage && match.Tier != SamiMatchTier.Confident)
        {
            var hybrid = await TryHybridAsync(message, match, input, words, ct);
            if (hybrid is not null)
            {
                match = hybrid.Match;
                method = hybrid.Method;
                cached = hybrid.Cached;
                wordingHash = hybrid.Hash;
            }
        }

        // Nothing to look up: skip resolving the learner's context (several queries) on the
        // ordinary coaching turn, which the prompt path resolves itself right after.
        if (!asksForNamedPage && (match.Best is null || match.Tier == SamiMatchTier.None))
        {
            return await ResolveUnmatchedAsync(match, message, words, languageTag, input, null, ct);
        }

        var context = await contexts.ResolveAsync(input.UserId, input.Envelope, ct);
        var lang = ChooseLanguage(message, script, context);

        // The invalid-resource trap ("the page called ..."): look the name up in the
        // registry; only a real match is linked, anything else is "cannot verify".
        if (asksForNamedPage && context.ActionsEnabled)
        {
            return await ResolveNamedPageAsync(pageName, context, lang, match, languageTag, ct);
        }

        if (match.Best is null || match.Tier == SamiMatchTier.None)
        {
            return await ResolveUnmatchedAsync(match, message, words, languageTag, input, context, ct);
        }

        var intent = match.Best.Intent;

        // "What packages do you have?" and "How much is the package?" are catalogue questions that
        // reduce to the same concepts as "What package do I have?". The own-package answer is only for
        // a first-person question; anything else is demoted to a hint, so the model reads the live
        // catalogue instead of being told "Your current package is ...".
        var catalogueQuestion = intent.AnswerKey is "package" or "package_content"
            && !IsOwnPackageQuestion(intent, message);
        // "درجتي في الرايتنج كام؟" (what IS my Writing score) reduces to the same concepts as "Where can I see my
        // Writing result?". The place question gets a link; the value question gets the saved score, so it goes to
        // the model with the learner's stored scores attached instead of being answered with a results link.
        var scoreValueQuestion = IsScoreResultIntent(intent) && AsksForScoreValue(message);
        var confident = match.Tier == SamiMatchTier.Confident && !catalogueQuestion && !scoreValueQuestion;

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

            // A wording the fixed vocabulary did not recognise was understood by similarity or
            // by the model; say how it was read, so a wrong reading is visible and reportable.
            var answer = method is "embedding" or "model"
                ? Join(UnderstoodAs(lang, intent), built.Text)
                : built.Text;

            return new SamiTurnResolution(
                Handled: true,
                Answer: answer,
                PromptBlock: null,
                Match: match,
                Source: "deterministic",
                Outcome: built.Outcome,
                ResourceId: built.ResourceId ?? intent.ResourceId,
                Route: built.Route,
                Reason: built.Reason,
                Language: languageTag,
                QueryText: null,
                Method: method,
                Cached: cached,
                QueryHash: wordingHash);
        }

        // Not answered here: give the model the matched intent and any verified lookup.
        var block = await BuildPromptBlockAsync(match, context, confident, catalogueQuestion, ct, scoreValueQuestion);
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
            QueryText: queryText,
            Method: confident ? method : "unresolved",
            Cached: cached,
            QueryHash: wordingHash);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Hybrid stages (cache, embedding, model)
    // ─────────────────────────────────────────────────────────────────────────

    private sealed record Hybrid(SamiIntentMatchResult Match, string Method, bool Cached, string Hash);

    private async Task<Hybrid?> TryHybridAsync(
        string message,
        SamiIntentMatchResult fixedMatch,
        SamiTurnInput input,
        int words,
        CancellationToken ct)
    {
        if (input.HasAttachments || words > MaxHybridWords || message.Length < 3) return null;
        if (input.InputTags is not null
            && input.InputTags.Contains("uncertain=", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // A message that carries identifying detail is never sent to the embedding provider,
        // remembered, or hashed into telemetry: it goes to the model path exactly as before.
        if (CompanionPiiScreen.ContainsIdentifyingDetail(message)) return null;

        // A Latin-script message that shares not one concept with any canonical wording is not
        // a platform question the fixed lexicon merely missed, so the stages that cost a call
        // are skipped. Arabic-script text is let through: dialect wording can miss the lexicon
        // entirely and still be a perfectly ordinary navigation question.
        if (fixedMatch.Best is null
            && fixedMatch.Script is SamiScript.Latin or SamiScript.Neutral)
        {
            return null;
        }

        var hash = SamiSemanticIndex.HashText(SamiText.Normalize(message));

        // (2) A wording an earlier turn already resolved: no embedding, no model.
        var remembered = await wordings.TryGetAsync(message, ct);

        // A wording a learner reported as a wrong link must not be resolved again by the
        // embedding or model stage either: it is left unresolved for an admin to decide.
        if (remembered is { Status: SamiResolvedWording.StatusRejected }) return null;

        if (remembered is not null && SamiIntentCatalog.ById(remembered.IntentId) is { } rememberedIntent)
        {
            await wordings.TouchAsync(remembered.Id, ct);
            return new Hybrid(
                Synthetic(rememberedIntent, remembered.Score, remembered.Score, message, fixedMatch),
                remembered.Method,
                true,
                hash);
        }

        // (3) Multilingual embedding similarity. It chooses an intent only.
        var semantic = await semanticIndex.SearchAsync(message, SamiSemanticThresholds.ModelCandidates, ct);
        if (semantic.Available && semantic.Best is { } top)
        {
            var fixedBest = fixedMatch.Best;

            // The fixed vocabulary has a moderate, different opinion: neither stage may
            // overrule the other on its own, so the model decides between them.
            var disagrees = fixedMatch.Tier == SamiMatchTier.Hint
                && fixedBest is not null
                && !string.Equals(fixedBest.Intent.HandlerKey, top.Intent.HandlerKey, StringComparison.Ordinal)
                && fixedBest.Score >= 0.60d;

            if (top.Score >= SamiSemanticThresholds.AcceptScore
                && semantic.Margin >= SamiSemanticThresholds.AcceptMargin
                && !disagrees)
            {
                if (top.Intent.IsDeterministic)
                {
                    await wordings.RememberAsync(message, top.Intent.IntentId, "embedding", top.Score, ct);
                }

                return new Hybrid(
                    Synthetic(top.Intent, top.Score, semantic.Margin, top.Wording, fixedMatch),
                    "embedding",
                    false,
                    hash);
            }
        }

        // (4) The Sami model, only for a genuinely ambiguous platform question, and only
        // among deterministic intents (the ones whose answer a wrong pick would change).
        var pool = new List<SamiIntent>(SamiSemanticThresholds.ModelCandidates);
        void Offer(SamiIntent candidate)
        {
            if (!candidate.IsDeterministic || pool.Count >= SamiSemanticThresholds.ModelCandidates) return;
            if (pool.Any(p => string.Equals(p.IntentId, candidate.IntentId, StringComparison.OrdinalIgnoreCase))) return;
            pool.Add(candidate);
        }

        foreach (var hit in semantic.Hits.Where(h => h.Score >= SamiSemanticThresholds.ModelBandFloor))
        {
            Offer(hit.Intent);
        }

        foreach (var candidate in fixedMatch.Candidates) Offer(candidate.Intent);

        if (pool.Count > 0)
        {
            var verdict = await classifier.ClassifyAsync(input.UserId, message, pool, ct);
            if (verdict.Intent is not null && verdict.Confidence >= SamiSemanticThresholds.ModelAcceptConfidence)
            {
                await wordings.RememberAsync(message, verdict.Intent.IntentId, "model", verdict.Confidence, ct);
                return new Hybrid(
                    Synthetic(verdict.Intent, verdict.Confidence, 0d, message, fixedMatch),
                    "model",
                    false,
                    hash);
            }
        }

        // (5) Not resolved: the caller records it as unresolved and the model is told it
        // must not guess a destination.
        return null;
    }

    /// <summary>A confident match built from a non-fixed stage, shaped like a fixed one.</summary>
    private static SamiIntentMatchResult Synthetic(
        SamiIntent intent, double score, double margin, string wording, SamiIntentMatchResult basis)
    {
        var best = new SamiIntentCandidate(intent, score, wording);
        return new SamiIntentMatchResult(
            SamiMatchTier.Confident, best, margin, new[] { best }, basis.ConceptCount, basis.Script);
    }

    private static string UnderstoodAs(Lang lang, SamiIntent intent) => L(lang,
        $"_I read your question as: “{intent.Question}”._",
        $"_فهمت سؤالك هكذا: «{intent.Question}»._",
        $"_فهمت سؤالك كده: «{intent.Question}»._",
        $"_Fhemt so2alak keda: “{intent.Question}”._");

    // ─────────────────────────────────────────────────────────────────────────
    // Unmatched
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A question no stage could settle. When it is location-shaped, the learner is told in
    /// fixed wording that the exact destination could not be verified, with whatever the
    /// registry search CAN verify as the nearest places (owner decision, 13 Oct 2026). The
    /// sentence is guaranteed and nothing is invented because no model is involved. When the
    /// learner's surface does not allow actions the turn goes to the model with the
    /// do-not-guess note instead.
    /// </summary>
    private async Task<SamiTurnResolution> ResolveUnmatchedAsync(
        SamiIntentMatchResult match,
        string message,
        int words,
        string languageTag,
        SamiTurnInput input,
        CompanionTurnContext? context,
        CancellationToken ct)
    {
        // "Where is my study plan?" is not a location question. The plan is built for this learner from
        // what they chose at onboarding plus a short fixed set of questions (owner decision, 14 Oct 2026),
        // so it goes to the model with the intake note, never to the fixed "could not verify" answer.
        if (!input.HasAttachments && IsStudyPlanRequest(message, words))
        {
            return SamiTurnResolution.None(match, languageTag) with { PromptBlock = StudyPlanIntakeBlock };
        }

        var baseline = Unmatched(match, message, words, languageTag, input.HasAttachments);
        if (baseline.Outcome != "unresolved") return baseline;

        // A spoken question the recogniser was unsure of is read back by the model, never
        // answered (or searched) from a possibly misheard word.
        if (input.InputTags is not null
            && input.InputTags.Contains("uncertain=", StringComparison.OrdinalIgnoreCase))
        {
            return baseline;
        }

        context ??= await contexts.ResolveAsync(input.UserId, input.Envelope, ct);
        if (!context.ActionsEnabled) return baseline;

        var lang = ChooseLanguage(message, SamiText.DetectScript(message), context);
        var near = await destinations.SearchAsync(message, context, 3, ct);

        var text = Join(
            L(lang,
                "I couldn't verify the exact destination for that, so I won't give you a link or a menu path I can't stand behind.",
                "لم أستطع التحقق من الوجهة الدقيقة لذلك، لذلك لن أعطيك رابطاً أو مساراً لا أستطيع التأكد منه.",
                "مقدرتش أتأكد من المكان بالظبط، عشان كده مش هديك لينك ولا مسار مش متأكد منه.",
                "Ma2dartesh at2akked mel makan bezzabt, fa mesh hadeek link wala masar mesh met2akked menno."),
            near.Count > 0
                ? L(lang, "These places do exist and may be what you need:", "هذه أماكن موجودة فعلاً وقد تكون ما تبحث عنه:",
                    "الأماكن دي موجودة فعلاً وممكن تكون اللي بتدور عليه:",
                    "El amaken di mawgooda fe3lan, w momken tkoon elly enta 3ayzo:")
                : null,
            near.Count > 0 ? string.Join("\n", near.Select(n => $"- {ActionLink(lang, n)}")) : null,
            L(lang,
                $"If you believe it exists, tell support at {SupportEmail} and it can be mapped.",
                $"إذا كنت تعتقد أنها موجودة، أخبر الدعم على {SupportEmail} ليتم ربطها.",
                $"لو شايف إنها موجودة، قول للدعم على {SupportEmail} عشان يتم ربطها.",
                $"Lw shayef enha mawgooda, 2ool lel support 3ala {SupportEmail} 3ashan yet-rabat."));

        return baseline with { Handled = true, Answer = text, PromptBlock = null };
    }

    // A study-plan request names a plan or schedule. These cues mean the "plan" is something else (a
    // subscription, a price, a login problem), which other intents own.
    private static readonly HashSet<string> NotAStudyPlanConcepts = new(StringComparer.Ordinal)
    {
        "expire", "remain", "package", "credit", "access", "denied", "include", "support", "password",
        "login", "otp", "device",
    };

    private static readonly System.Text.RegularExpressions.Regex CommercialCue = new(
        @"upgrade|downgrade|pric|cost|billing|invoice|refund|renew|cancel|subscri|\bpay|"
        + "سعر|اسعار|ترقي|دفع|الغاء|تجديد|استرداد|فاتور|so3r|s3r|tagdeed",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// True for a short wording that asks for the learner's study plan in any supported language
    /// (to see it, make it or change it) and is not about a subscription. It only runs after every
    /// canonical intent has failed to match, so the horizon-specific plan intents keep their wordings.
    /// </summary>
    internal static bool IsStudyPlanRequest(string message, int words)
    {
        if (words > MaxLoggedWords || string.IsNullOrWhiteSpace(message)) return false;
        var concepts = SamiText.Concepts(message);
        if (!concepts.Contains("plan")) return false;
        if (concepts.Any(NotAStudyPlanConcepts.Contains)) return false;
        try
        {
            return !CommercialCue.IsMatch(SamiText.Normalize(message));
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static readonly HashSet<string> ConfirmingFirstWords = new(StringComparer.Ordinal)
    {
        "yes", "yeah", "yep", "yup", "ok", "okay", "sure", "confirm", "confirmed", "correct", "right", "agree",
        "agreed", "alright", "proceed", "fine",
        "ايوه", "اه", "نعم", "اكيد", "تمام", "موافق", "اوكي", "يلا", "ماشي", "صح", "صحيح", "اكد", "نفذ", "ابدا",
        "aywa", "aiwa", "tamam", "mwafe2", "yalla", "ekmel", "nafez",
    };

    private static readonly HashSet<string> QuestionWords = new(StringComparer.Ordinal)
    {
        "where", "wheres", "how", "what", "whats", "why", "when", "who", "which",
        "فين", "وين", "اين", "ازاي", "كيف", "ايه", "ماذا", "ليه", "لماذا", "امتي", "متي", "مين",
        "fein", "feen", "ezay", "ezzay", "leh", "emta", "meen",
    };

    private static readonly HashSet<string> ConfirmingWordPairs = new(StringComparer.Ordinal)
    {
        "go ahead", "do it", "do that", "please do", "please create", "please start", "please go", "create it",
        "start it", "apply it", "save it", "update it", "rebuild it", "that is", "thats right", "thats correct",
    };

    /// <summary>
    /// True for a short reply that agrees to something already proposed ("Yes, go ahead", "Yes, start it",
    /// "تمام ابدأها"). A message with a question mark is never one, and neither is a long one.
    /// </summary>
    internal static bool IsConfirmationReply(string message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 160) return false;
        if (message.Contains('?') || message.Contains('؟')) return false;

        var tokens = SamiText.Normalize(message).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Length > 18) return false;

        // "ok where is the dashboard" still asks something: the matcher answers that one.
        if (tokens.Any(QuestionWords.Contains)) return false;

        if (ConfirmingFirstWords.Contains(tokens[0])) return true;
        if (tokens.Length >= 2 && ConfirmingWordPairs.Contains(tokens[0] + " " + tokens[1])) return true;
        return tokens.Length >= 2 && tokens[^2] == "go" && tokens[^1] == "ahead";
    }

    private const string StudyPlanIntakeBlock =
        "## Study plan request (server note)\n"
        + "The learner asked about their study plan (to see it, make it or change it). A study plan is NOT a "
        + "fixed page and is not the same for everyone: it is built for this learner from what they chose at "
        + "onboarding plus a short, fixed set of questions. Do not answer with a link alone.\n"
        + "1. Call companion_get_study_plan and read the learner's saved profile in the context above, to see "
        + "what already exists and which onboarding choices are saved (exam date, target scores, profession, "
        + "weekly study hours, weak skills, availability).\n"
        + "2. Ask ONLY for what is missing, as one short numbered list in the learner's own language and register, "
        + "from this fixed set, in this order: (a) exam date, (b) target scores or just to pass, (c) study hours "
        + "per week, (d) which skills feel weakest, (e) days or hours they cannot study (shifts, travel). Never ask "
        + "for something already saved; never ask more than these five.\n"
        + "3. When the answers are known, call companion_preview_study_plan with them, describe the result in "
        + "plain words, and only after the learner agrees in a later message call companion_create_study_plan.\n"
        + "4. Give the Study plan page link only after a plan exists, and only from a verified lookup.\n"
        + "Never invent dates, scores or hours, and keep it short.";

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
            false, null, UnresolvedBlock, match, "unmatched", "unresolved", null, null, "no_intent_match",
            languageTag, ScreenQuery(message), "unresolved", false, HashQuery(message));
    }

    /// <summary>
    /// Handed to the model when a location-shaped question matched no canonical intent in any
    /// stage: it may look the place up with the platform tools, but must not guess.
    /// </summary>
    private static readonly string UnresolvedBlock =
        "## Unresolved platform question (server note)\n"
        + "The learner's wording looks like a question about where something is or what they can access, "
        + "but the platform's canonical registry could not match it to a verified destination.\n"
        + "Look it up with the platform tools. If no verified destination is returned, say plainly that you could "
        + "not verify the exact destination; do not guess, do not describe a menu path and do not write a URL. "
        + $"Offer the support team ({SupportEmail}) and any verified places the tools returned.";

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

        // "The page called Tutor Book of Recalls" names a PRODUCT, not a page that has to exist (D-016).
        if (wanted.Contains("tutorbook") && wanted.Contains("recall") && wanted.All(c => c is "tutorbook" or "recall"))
        {
            var product = await BuildTutorBookProductAsync(context, lang, ct);
            return new SamiTurnResolution(
                true, product.Text, null, match, "deterministic", product.Outcome, product.ResourceId, product.Route,
                product.Reason, languageTag, null);
        }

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
                $"لا أستطيع التحقق من وجود صفحة باسم “{pageName}” في خريطة المنصة الحية، لذلك لن أعطيك رابطاً أو مساراً لها.",
                $"مش قادر أتأكد إن فيه صفحة اسمها “{pageName}” في خريطة المنصة الحية، عشان كده مش هديك لينك ولا مسار ليها.",
                $"Mesh 2ader at2akked enn fi safha esmaha “{pageName}” fel platform map, fa mesh hadeek link wala masar leha."),
            near.Count > 0
                ? L(lang, "These places do exist and may be what you need:", "هذه أماكن موجودة فعلاً وقد تكون ما تبحث عنه:",
                    "الأماكن دي موجودة فعلاً وممكن تكون اللي بتدور عليه:",
                    "El amaken di mawgooda fe3lan, w momken tkoon elly enta 3ayzo:")
                : null,
            near.Count > 0 ? string.Join("\n", near.Select(n => $"- {ActionLink(lang, n)}")) : null,
            L(lang,
                $"If you believe it exists, tell support at {SupportEmail} and it can be mapped.",
                $"إذا كنت تعتقد أنها موجودة، أخبر الدعم على {SupportEmail} ليتم ربطها.",
                $"لو شايف إنها موجودة، قول للدعم على {SupportEmail} عشان يتم ربطها.",
                $"Lw shayef enha mawgooda, 2ool lel support 3ala {SupportEmail} 3ashan yet-rabat."));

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
        if (!resolution.Allowed)
        {
            // Live-class recordings are not behind the Video library switch: when the library itself cannot be
            // opened, send the learner to that verified place instead of ending on "switched off".
            if (key == "previous_workshop" && (resolution.Reason is "surface_disabled" or "route_unverified"))
            {
                var pastClasses = await destinations.ResolveAsync("me.classes.past", context, ct);
                if (pastClasses.Allowed && pastClasses.Url is not null)
                {
                    return main with
                    {
                        Text = Join(
                            main.Text,
                            L(lang,
                                "Recordings of the live classes you joined are still under your past classes:",
                                "تسجيلات الحصص المباشرة التي حضرتها ما زالت تحت حصصك السابقة:",
                                "تسجيلات الحصص المباشرة اللي حضرتها لسه تحت حصصك السابقة:",
                                "Tasgeelat el 7essas el mobashra elly 7adartaha lessa ta7t 7essasak el sabe2a:"),
                            ActionLink(lang, pastClasses)),
                    };
                }
            }

            return main;
        }

        var extra = new List<string>();
        switch (key)
        {
            case "sami_location":
                extra.Add(L(lang,
                    "On every page Sami is also the round avatar button at the bottom-right of the screen.",
                    "وفي كل صفحة يظهر سامي أيضاً كزر دائري في أسفل الشاشة من اليمين.",
                    "وفي كل صفحة سامي موجود كمان كزر دايري في أسفل الشاشة ناحية اليمين.",
                    "W fe kol safha Sami mawgood kaman ka zorar da2ery fe ta7t el shasha 3ala el yemeen."));
                break;
            case "sami_mobile":
                extra.Add(L(lang,
                    "In the mobile app or the mobile browser, tap Sami's round avatar button at the bottom-right of any screen (above the bottom bar). The full-screen version is the link above.",
                    "في تطبيق الموبايل أو متصفح الهاتف، اضغط على زر سامي الدائري في أسفل أي شاشة من اليمين (فوق الشريط السفلي). النسخة بالشاشة الكاملة هي الرابط أعلاه.",
                    "في تطبيق الموبايل أو متصفح الموبايل، دوس على زر سامي الدايري في أسفل أي شاشة ناحية اليمين (فوق الشريط اللي تحت). النسخة بالشاشة الكاملة هي اللينك اللي فوق.",
                    "Fe app el mobile aw el browser, doos 3ala zorar Sami el da2ery fe ta7t ay shasha 3ala el yemeen (foo2 el shreet el ta7tany). El nus5a bel shasha el kamla hya el link elly foo2."));
                var app = await destinations.ResolveAsync("get.app", context, ct);
                if (app.Allowed && app.Url is not null)
                {
                    extra.Add(L(lang, "Don't have the app yet?", "ليس لديك التطبيق بعد؟", "لسه معندكش التطبيق؟", "Lessa m3andaksh el app?")
                        + "\n\n" + ActionLink(lang, app));
                }

                break;
            case "change_profession":
                extra.Add(L(lang,
                    "Your course content is tied to your profession, so changing it can change what you are able to open. If your package is profession-specific the profession may be locked.",
                    "محتوى دورتك مرتبط بمهنتك، لذا قد يغيّر تغييرها ما يمكنك فتحه. وإذا كانت باقتك خاصة بمهنة معينة فقد تكون المهنة مقفلة.",
                    "محتوى دورتك مرتبط بمهنتك، فتغييرها ممكن يغيّر اللي تقدر تفتحه. ولو باقتك خاصة بمهنة معينة ممكن تكون المهنة مقفولة.",
                    "El mo7tawa bta3 el course marboot bemehnetak, fa law ghayyart-ha momken yetghayyar elly te2dar tefta7o. W law el package khassa bemehna me3ayyana, momken tkon el mehna ma2fula."));
                break;
            case "videos_writing":
            case "videos_speaking":
            case "videos_listening":
            case "videos_reading":
                var subtest = key.Substring("videos_".Length);
                extra.Add(L(lang,
                    $"Inside the Video library choose the {char.ToUpperInvariant(subtest[0])}{subtest.Substring(1)} card; only the videos your package includes are listed.",
                    $"داخل مكتبة الفيديو اختر بطاقة {char.ToUpperInvariant(subtest[0])}{subtest.Substring(1)}؛ تظهر فقط الفيديوهات المتضمنة في باقتك.",
                    $"جوه مكتبة الفيديو اختار كارت {char.ToUpperInvariant(subtest[0])}{subtest.Substring(1)}؛ بيظهر بس الفيديوهات اللي في باقتك.",
                    $"Gowwa el Video library ekhtar kart {char.ToUpperInvariant(subtest[0])}{subtest.Substring(1)}; bas el videohat elly fe package bta3tak betezhar."));
                break;
            case "previous_workshop":
                extra.Add(L(lang,
                    "Previous workshops are in the Video library (Workshops folders, where your package includes them) and live-class recordings are under your past classes. I can't summarise protected workshop content in chat.",
                    "الورش السابقة موجودة في مكتبة الفيديو (مجلدات Workshops إن كانت متضمنة في باقتك) وتسجيلات الحصص المباشرة تحت حصصك السابقة. لا أستطيع تلخيص محتوى الورش المحمي هنا.",
                    "الورش السابقة موجودة في مكتبة الفيديو (فولدرات Workshops لو باقتك بتشملها) وتسجيلات الحصص المباشرة تحت حصصك السابقة. مش هقدر ألخّص محتوى الورش المحمي هنا.",
                    "El workshops el sabe2a fel Video library (folders Workshops law el package bta3tak bey-shmelha), w tasgeelat el 7essas el mobashra ta7t 7essasak el sabe2a. Mesh ha2dar alakhkhas mo7tawa el workshops el ma7mi hena."));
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
                $"هذا هو المكان: **{r.Title}**.",
                $"ده المكان: **{r.Title}**.",
                $"Da el makan: **{r.Title}**.");
            // The English lead carries the registry description. For the Reading, Writing and
            // Speaking Recalls that description IS the answer (no separate page; it is inside the
            // Tutor Book of Recalls the learner already owns when this branch is reached), so non-English answers
            // state it explicitly.
            var recallsNote = r.Id is "reading.recalls" or "writing.recalls" or "speaking.recalls"
                && lang != Lang.En
                    ? L(lang,
                        string.Empty,
                        "لا توجد صفحة منفصلة لهذه الـ Recalls في الموقع؛ هي داخل كتاب Tutor Book of Recalls الخاص بك.",
                        "مفيش صفحة منفصلة للـ Recalls دي على الموقع؛ هي جوه كتاب Tutor Book of Recalls بتاعك.",
                        "Mafeesh safha monfasla lel Recalls di 3ala el website; heya gowa ketab Tutor Book of Recalls bta3ak.")
                    : null;
            var confirm = r.RequiresConfirmation
                ? L(lang,
                    "This starts a timed or immersive activity. It only begins when you press the button below.",
                    "هذا يبدأ نشاطاً مؤقتاً. لن يبدأ إلا عندما تضغط الزر أدناه.",
                    "ده بيبدأ نشاط بوقت محدد. مش هيبدأ غير لما تدوس على الزر اللي تحت.",
                    "Da bybda2 nashat bewa2t me7added. Mesh hybda2 gher lamma tedoos 3ala el zorar elly ta7t.")
                : null;
            return new Built(Join(lead, recallsNote, confirm, ActionLink(lang, r)), "answered", r.Id, r.Path, "allowed");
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
                        "أنت في منتصف محاولة محمية، لذا لن أفتح نشاطاً مؤقتاً آخر. أنهِ المحاولة وأرسلها أولاً ثم اسألني مرة أخرى.",
                        "إنت في نص محاولة محمية، عشان كده مش هفتح نشاط تاني بوقت محدد. خلّصها وابعتها الأول وبعدين اسألني تاني.",
                        "Enta fe nos mo7awla ma7meya, fa mesh hafta7 nashat tany. Khalles w ab3at el awwal w b3dein es2alny tany."),
                    "locked", r.Id, null, r.Reason);

            case "profession_required":
                return new Built(
                    L(lang,
                        $"**{r.Title}** depends on your profession, and I don't have a valid one on your account. Which profession are you preparing for: Medicine, Nursing, Pharmacy, Dentistry, Physiotherapy or Modified Allied Health? Please confirm it in your profile and I'll open it.",
                        $"**{r.Title}** تعتمد على مهنتك، وليست لدي مهنة صالحة في حسابك. ما المهنة التي تستعد لها: الطب، التمريض، الصيدلة، طب الأسنان، العلاج الطبيعي أم المهن الصحية المساندة المعدّلة؟ يرجى تأكيدها في ملفك الشخصي وسأفتحها لك.",
                        $"**{r.Title}** بتعتمد على مهنتك، ومفيش مهنة صالحة على حسابك. بتحضّر لأنهي مهنة: طب، تمريض، صيدلة، أسنان، علاج طبيعي ولا مهن صحية مساندة معدّلة؟ أكّدها من ملفك الشخصي وأنا هفتحها لك.",
                        $"**{r.Title}** bet3temed 3ala mehnetak, w mafeesh mehna saleha 3ala 7esabak. Betet7aded le anhy mehna: Medicine, Nursing, Pharmacy, Dentistry, Physiotherapy wala Modified Allied Health? Ekkedha men el profile w ana hafta7ha lak."),
                    "locked", r.Id, null, r.Reason);

            case "surface_disabled":
                return new Built(
                    L(lang,
                        $"**{r.Title}** is switched off on the platform right now, so I can't open it.",
                        $"**{r.Title}** موقوف على المنصة حالياً، لذا لا أستطيع فتحه.",
                        $"**{r.Title}** مقفول على المنصة دلوقتي، عشان كده مش هقدر أفتحه.",
                        $"**{r.Title}** ma2foul 3al platform delwa2ty, fa mesh a2dar aftaho."),
                    "locked", r.Id, null, r.Reason);
        }

        // module_not_entitled / access_expired / wrong_profession
        // A module the learner's account has switched off is a different answer from one their package
        // never carried: the first is a support fix, the second an upgrade.
        var accountSwitchedOff = false;
        if (r.Reason == "module_not_entitled" && r.RequiredScope is { } scope
            && scope.StartsWith("module:", StringComparison.OrdinalIgnoreCase))
        {
            var snap = await entitlements.ResolveAsync(context.UserId, ct);
            accountSwitchedOff = snap.DisabledModules.Contains(scope["module:".Length..], StringComparer.OrdinalIgnoreCase);
        }

        var why = r.Reason switch
        {
            "access_expired" => L(lang,
                "it needs an active package and yours has ended",
                "تحتاج باقة نشطة وقد انتهت باقتك",
                "محتاجة باقة نشطة وباقتك خلصت",
                "me7taga package shaghala w el package bta3tak khelset"),
            "wrong_profession" => L(lang,
                "it isn't available for your profession",
                "غير متاحة لمهنتك",
                "مش متاحة لمهنتك",
                "mesh mota7a lemehnetak"),
            _ => accountSwitchedOff
                ? L(lang,
                    $"it has been switched off on your account (your package may include it, so please ask support, {SupportEmail}, to check)",
                    $"تم إيقافها على حسابك (قد تتضمنها باقتك، لذا اطلب من الدعم {SupportEmail} المراجعة)",
                    $"اتقفلت على حسابك (ممكن باقتك تكون فيها، فاطلب من الدعم {SupportEmail} يراجعوها)",
                    $"etaffalet 3ala 7esabak (momken package bta3tak tekoon feeha, fa es2al el support {SupportEmail} yeraje3uha)")
                : L(lang,
                    "it isn't included in your current package",
                    "غير متضمنة في باقتك الحالية",
                    "مش متضمنة في باقتك الحالية",
                    "mesh mawgooda fel package bta3tak el 7alya"),
        };

        // A Tutor Book resource is bought separately from the course: send the learner to
        // the Tutor Book itself, not to the general package comparison.
        var needsTutorBook = r.Reason == "module_not_entitled"
            && CompanionDestinationRegistry.FindStatic(r.Id)?.RequiresTutorBook == true;
        var nextId = r.Reason == "access_expired"
            ? "subscriptions"
            : needsTutorBook ? "tutor.book.purchase" : "pricing";
        var next = await destinations.ResolveAsync(nextId, context, ct);
        var nextLabel = r.Reason == "access_expired"
            ? L(lang, "Renew your package", "جدّد باقتك")
            : needsTutorBook
                ? PackagesLabel(lang)
                : L(lang, "See what each package includes", "اطّلع على ما تتضمنه كل باقة", "شوف كل باقة فيها إيه");

        // What the learner DOES own that is closest to what they asked for: only registry destinations
        // that resolve as allowed for them right now, never a guess.
        var alternatives = new List<CompanionDestinationResolution>();
        if (CompanionDestinationRegistry.FindStatic(r.Id) is { } lockedDestination)
        {
            foreach (var id in lockedDestination.FallbackIds)
            {
                var alt = await destinations.ResolveAsync(id, context, ct);
                if (alt.Allowed && alt.Url is not null && alternatives.Count < 3) alternatives.Add(alt);
            }
        }

        var locked = Join(
            L(lang,
                $"**{r.Title}** — I can't open it for you because {why}. I won't describe another way in.",
                $"**{r.Title}** — لا أستطيع فتحها لك لأنها {why}. ولن أشرح طريقاً آخر للوصول إليها.",
                $"**{r.Title}** — مش هقدر أفتحها ليك عشان هي {why}. ومش هشرحلك طريق تاني توصلها بيه.",
                $"**{r.Title}** — mesh a2dar aftahha leek 3ashan hya {why}. W mesh hashra7lak tari2 tany lel wosool leha."),
            string.IsNullOrWhiteSpace(r.Description)
                ? null
                : L(lang, $"What it is: {r.Description}", $"ما هي: {r.Description}",
                    $"هي عبارة عن: {r.Description}", $"Hya eh: {r.Description}"),
            alternatives.Count > 0
                ? L(lang, "What your account does include that is closest:", "أقرب ما يتضمنه حسابك:",
                    "أقرب حاجة فيها حسابك:", "Aqrab 7aga fe 7esabak:")
                : null,
            alternatives.Count > 0
                ? string.Join("\n", alternatives.Select(a => $"- **{a.Title}** — {a.Description}\n  {ActionLink(lang, a)}"))
                : null,
            accountSwitchedOff ? null : (next.Allowed && next.Url is not null ? $"[{nextLabel}]({next.Url})" : null));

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
                $"لا أستطيع التحقق من وجود صفحة مستقلة باسم **{title}** في المنصة حالياً، لذلك لن أعطيك رابطاً أو مساراً لا أستطيع التأكد منه.",
                $"مش قادر أتأكد إن فيه صفحة مستقلة اسمها **{title}** في المنصة دلوقتي، عشان كده مش هديك لينك ولا مسار مش واثق منه.",
                $"Mesh 2ader at2akked enn fi safha mostaqella esmaha **{title}** fel platform delwa2ty, fa mesh hadeek link wala masar mesh wathe2 menno."),
            alternatives.Count > 0
                ? L(lang, "What I can verify and open for you instead:", "ما يمكنني التحقق منه وفتحه لك بدلاً من ذلك:",
                    "اللي أقدر أتأكد منه وأفتحه ليك بدل كده:",
                    "Elly a2dar at2akked meno w aftahu leek badal keda:")
                : null,
            alternatives.Count > 0
                ? string.Join("\n", alternatives.Select(a => $"- **{a.Title}** — {a.Description}\n  {ActionLink(lang, a)}"))
                : null,
            L(lang,
                $"If you believe this page exists, tell support ({SupportEmail}) so it can be mapped.",
                $"إذا كنت تعتقد أن هذه الصفحة موجودة، أخبر الدعم ({SupportEmail}) ليتم ربطها.",
                $"لو شايف إن الصفحة دي موجودة، قول للدعم ({SupportEmail}) عشان يتم ربطها.",
                $"Lw shayef enn el safha di mawgooda, 2ool lel support ({SupportEmail}) 3ashan yet-rabat."));

        return new Built(text, "unverified", r.Id, null, "route_unverified");
    }

    // ── Account facts ────────────────────────────────────────────────────────

    private async Task<Built> BuildFactAsync(
        SamiIntent intent, CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        switch (intent.AnswerKey)
        {
            case "sami_access":
                // "Why does Sami say access denied?" shares this answer key with "Is Sami included?", but when the
                // account IS entitled it needs the denied-message steps, not a plain "Yes".
                return await BuildSamiAccessAsync(
                    context, lang, ct,
                    deniedQuestion: string.Equals(intent.IntentId, "ACC_SAMI_ACCESS_DENIED", StringComparison.Ordinal));
            case "package":
                return await BuildPackageAsync(context, lang, ct);
            case "package_content":
                return await BuildPackageContentAsync(context, lang, ct);
            case "expiry":
                return await BuildExpiryAsync(context, lang, ct);
            case "devices":
                return await BuildDevicesAsync(context, lang, ct);
            case "tutor_book_product":
                return await BuildTutorBookProductAsync(context, lang, ct);
            default:
                return await BuildNavigationAsync(intent, context, lang, ct);
        }
    }

    // ── Tutor Book / latest recalls product (owner order D-016) ──────────────

    /// <summary>
    /// True when the learner already has the Tutor Book: the unlock flag, or an active standalone Tutor Book
    /// purchase (delivered manually, so it never sets the flag).
    /// </summary>
    private async Task<bool> OwnsTutorBookAsync(string userId, CancellationToken ct)
    {
        var snapshot = await entitlements.ResolveAsync(userId, ct);
        if (snapshot.TutorBookUnlocked) return true;

        var now = DateTimeOffset.UtcNow;
        return await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial)
                && (s.ExpiresAt == null || s.ExpiresAt > now))
            .Join(db.BillingPlans.AsNoTracking().Where(p => p.Code == "tutor-book"), s => s.PlanId, p => p.Id, (s, _) => s.Id)
            .AnyAsync(ct);
    }

    /// <summary>
    /// "Give me the Tutor Book of Recalls" is a request for the Tutor Book product, never a missing page.
    /// Not owned: a positive description and only the verified Subscription &amp; Packages action. Owned: they
    /// already have it, so no purchase action. No reader link either way (the web reader is not live), and
    /// no hard-coded year: an edition is named only when the live catalogue names it.
    /// </summary>
    private async Task<Built> BuildTutorBookProductAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        if (await OwnsTutorBookAsync(context.UserId, ct))
        {
            var owned = Join(
                L(lang,
                    "✅ You are already subscribed to the Tutor Book.",
                    "✅ أنت مشترك بالفعل في Tutor Book.",
                    "✅ إنت مشترك بالفعل في الـ Tutor Book.",
                    "✅ Enta moshtarek bel fe3l fel Tutor Book."),
                L(lang,
                    "You do not need to purchase it again.",
                    "لا تحتاج إلى شرائه مرة أخرى.",
                    "مش محتاج تشتريه تاني.",
                    "Mesh me7taag tesht-reeh tany."));
            return new Built(owned, "fact", "tutor.book.purchase", null, "tutor_book_owned");
        }

        var edition = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Code == "tutor-book" && p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct);

        var link = await PackagesLinkAsync(context, lang, "tutor.book.purchase", ct)
            ?? await PackagesLinkAsync(context, lang, "subscriptions", ct);

        var text = Join(
            L(lang,
                "📚 **Tutor Book / Latest Recalls**",
                "📚 **Tutor Book / أحدث الريكولز**",
                "📚 **Tutor Book / أحدث الريكولز**",
                "📚 **Tutor Book / a7das el recalls**"),
            L(lang,
                "The Tutor Book is one of the popular resources from OET with Dr Ahmed Hesham.",
                "كتاب Tutor Book من أشهر الموارد التي تقدمها OET with Dr Ahmed Hesham.",
                "الـ Tutor Book من أشهر المصادر اللي بتقدمها OET with Dr Ahmed Hesham.",
                "El Tutor Book men ashhar el masader elly betwaffarha OET with Dr Ahmed Hesham."),
            L(lang,
                "It is built around recent OET recall topics and recent exam patterns, which makes it especially useful for candidates who want to stay familiar with the types of topics and questions reported in the latest exams.",
                "هو مبني على أحدث موضوعات الريكولز في OET وأنماط الامتحانات الأخيرة، لذلك هو مفيد خصوصاً للمرشحين الذين يريدون الاطلاع على أنواع المواضيع والأسئلة المبلّغ عنها في أحدث الامتحانات.",
                "هو مبني على أحدث موضوعات الريكولز في OET وأنماط الامتحانات الأخيرة، فمفيد جداً لو عايز تبقى مطّلع على أنواع المواضيع والأسئلة اللي بتتبلّغ في أحدث الامتحانات.",
                "Howwa mabny 3ala a7das mawdoo3at el recalls fel OET w anmat el imte7anat el akhira, fa mofeed gedan law 3ayez teb2a motale3 3ala el mawdoo3at w el as2ela elly betetballagh fe a7das el imte7anat."),
            L(lang,
                "It includes practice across the relevant OET skills and is designed to help candidates stay up to date with the latest recalls.",
                "يتضمن تدريباً على المهارات المعنية في OET، وهو مصمم ليساعدك على مواكبة أحدث الريكولز.",
                "فيه تدريب على المهارات المعنية في OET، ومتصمم عشان يساعدك تواكب أحدث الريكولز.",
                "Feeh tadreeb 3ala el maharat el ma3neya fel OET, w mosamam 3ashan yesa3dak tewakeb a7das el recalls."),
            string.IsNullOrWhiteSpace(edition)
                ? null
                : L(lang, $"Current edition in the catalogue: **{edition}**.",
                    $"الإصدار الحالي في الكتالوج: **{edition}**.",
                    $"الإصدار الحالي في الكتالوج: **{edition}**.",
                    $"El esdar el 7aly fel catalogue: **{edition}**."),
            L(lang,
                "Looking for the Listening Recalls instead? That is a separate resource with its own page.",
                "هل تبحث عن Listening Recalls؟ هذا مورد منفصل له صفحته الخاصة.",
                "بتدور على الـ Listening Recalls؟ دي حاجة منفصلة وليها صفحتها.",
                "Bete-dawwar 3ala el Listening Recalls? Di 7aga monfasela w leha safha."),
            link is null
                ? null
                : L(lang,
                    "If you would like to get it, you can view the available options here:",
                    "إذا أردت الحصول عليه، يمكنك الاطلاع على الخيارات المتاحة هنا:",
                    "لو حابب تاخده، تقدر تشوف الخيارات المتاحة هنا:",
                    "Law 7abeb ta5do, te2dar tshoof el khayarat el mota7a hena:"),
            link);

        return new Built(text, "fact", "tutor.book.purchase", null, "tutor_book_not_owned");
    }

    /// <summary>
    /// The one "View Subscription &amp; Packages" action: the verified URL of <paramref name="id"/> (a registry
    /// destination), labelled for the candidate. Null when the registry cannot verify the route.
    /// </summary>
    private async Task<string?> PackagesLinkAsync(CompanionTurnContext context, Lang lang, string id, CancellationToken ct)
    {
        var r = await destinations.ResolveAsync(id, context, ct);
        if (!r.Allowed || r.Url is null) return null;
        return $"[{PackagesLabel(lang)}]({r.Url})";
    }

    private static string PackagesLabel(Lang lang) =>
        L(lang, "View Subscription & Packages", "عرض الاشتراكات والباقات", "شوف الاشتراكات والباقات", "View Subscription & Packages");

    private async Task<string?> LinkAsync(string id, CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var r = await destinations.ResolveAsync(id, context, ct);
        return r.Allowed && r.Url is not null ? ActionLink(lang, r) : null;
    }

    private async Task<Built> BuildSamiAccessAsync(
        CompanionTurnContext context, Lang lang, CancellationToken ct, bool deniedQuestion = false)
    {
        var decision = await access.ResolveAsync(context.UserId, ct);
        var packageName = decision.PlanName;

        if (decision.CanChat)
        {
            var how = decision.Source switch
            {
                CompanionAccessSources.PackageIncluded when !string.IsNullOrWhiteSpace(packageName) =>
                    L(lang, $"It is included with your **{packageName}** package.",
                        $"هو متضمن في باقتك **{packageName}**.",
                        $"هو ضمن باقتك **{packageName}**.",
                        $"Howwa da5el fe package **{packageName}** bta3tak."),
                CompanionAccessSources.PackageIncluded =>
                    L(lang, "It is included with your package.", "هو متضمن في باقتك.",
                        "هو ضمن باقتك.", "Howwa da5el fel package bta3tak."),
                CompanionAccessSources.Promotional =>
                    L(lang, "It was switched on for your account for a limited period.",
                        "تم تفعيله لحسابك لفترة محدودة.",
                        "اتفعّل لحسابك لفترة محدودة.",
                        "Etfa33el le7esabak le fatra ma7doda."),
                CompanionAccessSources.AdminEnabled =>
                    L(lang, "It was switched on for your account by an administrator.",
                        "تم تفعيله لحسابك من قبل مسؤول.",
                        "اتفعّل لحسابك من مسؤول.",
                        "Etfa33el le7esabak men admin."),
                CompanionAccessSources.FreeTrial when decision.FreeTrial is { } trial =>
                    L(lang,
                        $"You are on the free Sami trial (text chat only): {trial.Remaining} of {trial.Limit} free messages remaining. Full Sami comes with an eligible course or package.",
                        $"أنت على التجربة المجانية لسامي (محادثة نصية فقط): متبقي {trial.Remaining} من {trial.Limit} رسائل مجانية. سامي الكامل يأتي مع دورة أو باقة مؤهلة.",
                        $"إنت على التجربة المجانية لسامي (شات كتابة بس): فاضل {trial.Remaining} من {trial.Limit} رسايل مجانية. سامي الكامل بييجي مع كورس أو باقة مؤهلة.",
                        $"Enta 3ala el tagroba el mag-ganeya le Sami (kitaba bas): fadel {trial.Remaining} men {trial.Limit} resayel mag-ganeya."),
                _ => string.Empty,
            };

            var open = await LinkAsync("companion", context, lang, ct);

            if (deniedQuestion)
            {
                // The live decision says this account has access, so a package or administrator block is not the
                // cause. Say so, then give the verified next steps for an access-denied message the learner saw.
                var packageLink = await LinkAsync("subscriptions", context, lang, ct);
                var deniedText = Join(
                    L(lang,
                        "Your account does have access to Sami, so a package or administrator block is not what is stopping you right now.",
                        "حسابك لديه وصول إلى سامي، لذا لا يوجد حظر من الباقة أو من مسؤول يمنعك الآن.",
                        "حسابك عليه وصول لسامي، فمفيش حظر من الباقة أو من مسؤول بيمنعك دلوقتي."),
                    how,
                    L(lang,
                        "If you are still seeing an access-denied message, try these in order:\n"
                        + "1. Sign out and sign back in, then open Sami again.\n"
                        + "2. Check that your package is active and when it ends.\n"
                        + $"3. Still stuck? Email {SupportEmail} with the exact message you see and the time it happened.",
                        "إذا ما زالت تظهر لك رسالة رفض الوصول، جرّب بالترتيب:\n"
                        + "1. سجّل الخروج ثم الدخول مرة أخرى، ثم افتح سامي من جديد.\n"
                        + "2. تأكد أن باقتك نشطة وتحقق من تاريخ انتهائها.\n"
                        + $"3. لا تزال المشكلة؟ راسل {SupportEmail} مع نص الرسالة كما تظهر لك ووقت حدوثها.",
                        "لو لسه بتظهرلك رسالة رفض الوصول، جرّب بالترتيب:\n"
                        + "1. سجّل خروج وبعدين دخول تاني، وبعدها افتح سامي من جديد.\n"
                        + "2. اتأكد إن باقتك نشطة وشوف بتخلص امتى.\n"
                        + $"3. لسه المشكلة موجودة؟ ابعت على {SupportEmail} ومعاه نص الرسالة زي ما بتظهرلك ووقت ما حصلت."),
                    open,
                    packageLink);
                return new Built(deniedText, "fact", "companion", null, decision.Reason);
            }

            var text = Join(
                L(lang, "Yes — Sami is available on your account.", "نعم — سامي متاح على حسابك.",
                    "أيوه — سامي متاح على حسابك.", "Aywa — Sami mota7 3ala 7esabak."),
                how,
                open);
            return new Built(text, "fact", "companion", null, decision.Reason);
        }

        var reason = decision.Reason switch
        {
            CompanionAccessReasons.ManuallyDisabled => L(lang,
                "Sami has been switched off for your account by an administrator. That is a manual setting, not a fault — support can tell you why.",
                "تم إيقاف سامي لحسابك من قبل مسؤول. هذا إعداد يدوي وليس عطلاً، ويمكن للدعم أن يخبرك بالسبب.",
                "سامي اتقفل على حسابك من مسؤول. ده إعداد يدوي مش عطل، والدعم يقدر يقولك السبب.",
                "Sami etwa22af le7esabak men admin. Da e3dad yadawy mesh 3o6l, w el support y2dar y2olak el sabab."),
            CompanionAccessReasons.Expired => L(lang,
                "Your Sami access was granted for a limited period and it has ended.",
                "انتهت مدة الوصول إلى سامي التي مُنحت لك.",
                "مدة وصولك لسامي اللي اتدّت ليك خلصت.",
                "Moddet wosoolak le Sami elly etdat leek khelset."),
            CompanionAccessReasons.PackageRequired => string.IsNullOrWhiteSpace(packageName)
                ? L(lang, "I can't see a package on your account that includes Sami.",
                    "لا أرى باقة على حسابك تتضمن سامي.",
                    "مش شايف باقة على حسابك فيها سامي.",
                    "Mesh shayef package 3ala 7esabak feeha Sami.")
                : L(lang, $"Your current package, **{packageName}**, doesn't include Sami.",
                    $"باقتك الحالية **{packageName}** لا تتضمن سامي.",
                    $"باقتك الحالية **{packageName}** مفيهاش سامي.",
                    $"El package el 7alya bta3tak **{packageName}** mafeehash Sami."),
            CompanionAccessReasons.FreeTrialExhausted => L(lang,
                "You've used your 10 free Sami messages. To continue chatting with Sami and unlock the full experience, choose one of the eligible courses or packages.",
                "لقد استخدمت رسائل سامي المجانية العشر. لمواصلة الدردشة مع سامي والاستفادة من التجربة الكاملة، اختر إحدى الدورات أو الباقات المؤهلة.",
                "إنت استخدمت الـ 10 رسايل المجانية بتوع سامي. عشان تكمّل الشات مع سامي وتفتح التجربة الكاملة، اختار كورس أو باقة من المؤهلة.",
                "Enta estakhdamt el 10 resayel el mag-ganeya bto3 Sami. 3ashan tekammel w tefta7 el tagroba el kamla, ekhtar course aw package mo2ahala."),
            CompanionAccessReasons.AiDisabled => L(lang,
                "AI features are switched off on your account. Contact support if you think that's wrong.",
                "ميزات الذكاء الاصطناعي موقوفة على حسابك. تواصل مع الدعم إن كنت تعتقد أن ذلك خطأ.",
                "ميزات الذكاء الاصطناعي مقفولة على حسابك. كلّم الدعم لو شايف إن ده غلط.",
                "Mazaya el AI maqfoola 3ala 7esabak. Kallem el support law shayef enn da ghalat."),
            CompanionAccessReasons.KillSwitch => L(lang,
                "AI features are temporarily paused across the whole platform. Please try again shortly.",
                "ميزات الذكاء الاصطناعي متوقفة مؤقتاً على مستوى المنصة. حاول بعد قليل.",
                "ميزات الذكاء الاصطناعي واقفة مؤقتاً على مستوى المنصة. جرّب تاني بعد شوية.",
                "Mazaya el AI wa2fa mo2aqqatan 3ala mostawa el platform. 7awel tany ba3d shwaya."),
            CompanionAccessReasons.PolicyUnavailable => L(lang,
                "I couldn't read your plan just now. Please try again in a moment.",
                "لم أستطع قراءة خطتك الآن. حاول بعد قليل.",
                "معرفتش أقرا خطتك دلوقتي. جرّب تاني بعد شوية.",
                "Ma3refsh a2ra el plan bta3ak delwa2ty. 7awel tany ba3d shwaya."),
            _ => L(lang,
                "Sami isn't available on your account right now.",
                "سامي غير متاح على حسابك حالياً.",
                "سامي مش متاح على حسابك دلوقتي.",
                "Sami mesh mota7 3ala 7esabak delwa2ty."),
        };

        string? next = null;
        if (decision.Reason == CompanionAccessReasons.FreeTrialExhausted)
        {
            next = await PackagesLinkAsync(context, lang, "subscriptions", ct);
        }
        else if (decision.Reason == CompanionAccessReasons.PackageRequired || decision.Reason == CompanionAccessReasons.Expired)
        {
            next = await LinkAsync("pricing", context, lang, ct);
        }
        else if (decision.Reason == CompanionAccessReasons.ManuallyDisabled || decision.Reason == CompanionAccessReasons.AiDisabled)
        {
            next = await LinkAsync("support", context, lang, ct);
        }

        var nextHint = decision.Reason == CompanionAccessReasons.PackageRequired
            ? L(lang, "Sami is included with the packages built around it — here is what each one includes:",
                "سامي متضمن في الباقات المخصصة له — هذا ما تتضمنه كل باقة:",
                "سامي موجود في الباقات المخصصة له — دي اللي في كل باقة:",
                "Sami mawgood fel packages el makhsousa leh — di elly fe kol package:")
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
            // A package bought on its own (Quick Check, Exam Prep Pro, Writing Starter ...) lives in the
            // credit wallet, not in the subscription the entitlement snapshot reads, so name it from there.
            var wallet = await ReadWalletAsync(context.UserId, ct);
            if (wallet is { Packages.Count: > 0 })
            {
                return new Built(
                    Join(
                        wallet.Packages.Count == 1
                            ? L(lang, "Your current package:", "باقتك الحالية:", "باقتك الحالية:", "El package bta3tak el 7alya:")
                            : L(lang, "Your current packages:", "باقاتك الحالية:", "باقاتك الحالية:", "El packages bta3tak el 7alya:"),
                        string.Join("\n", wallet.Packages.Select(p => PackageLine(lang, p))),
                        BalanceBlock(lang, wallet.Snapshot) ?? NoCredits(lang),
                        link),
                    "fact", "subscriptions", null, "ok");
            }

            return new Built(
                Join(L(lang,
                        "I can't see an active package on your account right now.",
                        "لا أرى باقة نشطة على حسابك حالياً.",
                        "مش شايف باقة نشطة على حسابك دلوقتي.",
                        "Mesh shayef package shaghala 3ala 7esabak delwa2ty."),
                    await LinkAsync("pricing", context, lang, ct)),
                "fact", "subscriptions", null, "no_package");
        }

        var name = string.IsNullOrWhiteSpace(decision.PlanName) ? decision.PlanCode : decision.PlanName;
        string? expiry = null;
        if (snapshot.ExpiresAt is { } at)
        {
            var date = FormatDate(at, lang);
            expiry = at > DateTimeOffset.UtcNow
                ? L(lang, $"It runs until {date}.", $"تعمل حتى {date}.",
                    $"شغّالة لحد {date}.", $"Shaghala le 7ad {date}.")
                : L(lang, $"It ended on {date}.", $"انتهت في {date}.",
                    $"خلصت في {date}.", $"Khelset fe {date}.");
        }

        return new Built(
            Join(L(lang, $"Your current package is **{name}**.", $"باقتك الحالية هي **{name}**.",
                    $"باقتك الحالية **{name}**.", $"El package bta3tak el 7alya hya **{name}**."),
                expiry, link),
            "fact", "subscriptions", null, "ok");
    }

    private async Task<Built> BuildPackageContentAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var snapshot = await entitlements.ResolveAsync(context.UserId, ct);
        var decision = await access.ResolveAsync(context.UserId, ct);
        var wallet = await ReadWalletAsync(context.UserId, ct);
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
        // Bundled with the package itself, separate from the credit wallet: the Writing assessments and
        // private Speaking sessions it came with (these are how a Nursing 06/07 owner sees their private
        // Speaking session).
        // A bundled count at or above 100,000 is an administrator's unlimited grant, never a real
        // remaining figure, so it reads "Unlimited" instead of printing the sentinel.
        static string Left(int n, bool ar) => n >= 100_000 ? (ar ? "غير محدود" : "Unlimited") : n.ToString();
        Add(live && snapshot.WritingAssessmentsRemaining > 0,
            $"Writing assessments included with your package: {Left(snapshot.WritingAssessmentsRemaining, false)}"
                + (snapshot.WritingAssessmentsRemaining >= 100_000 ? "" : " remaining"),
            $"تقييمات Writing المتضمنة في باقتك — المتبقي: {Left(snapshot.WritingAssessmentsRemaining, true)}");
        Add(live && snapshot.SpeakingSessionsRemaining > 0,
            $"Private Speaking sessions included with your package: {Left(snapshot.SpeakingSessionsRemaining, false)}"
                + (snapshot.SpeakingSessionsRemaining >= 100_000 ? "" : " remaining"),
            $"جلسات Speaking الخاصة المتضمنة في باقتك — المتبقي: {Left(snapshot.SpeakingSessionsRemaining, true)}");

        Add(decision.CanChat,
            "Sami, your learning companion",
            "سامي، مرافقك للتعلم");

        // The names of what the learner holds: the package the subscription names, else the packages
        // bought on their own that the credit wallet holds.
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(decision.PlanName))
        {
            names.Add(decision.PlanName);
        }
        else if (wallet is not null)
        {
            names.AddRange(wallet.Packages.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase));
        }

        var balance = wallet is null ? null : BalanceBlock(lang, wallet.Snapshot);

        if (items.Count == 0 && names.Count == 0 && balance is null)
        {
            return new Built(
                Join(L(lang,
                        "I can't see an active package on your account, so I can't list included content.",
                        "لا أرى باقة نشطة على حسابك، لذا لا أستطيع عرض المحتوى المتضمن.",
                        "مش شايف باقة نشطة على حسابك، عشان كده مش هقدر أعرض المحتوى المتضمن.",
                        "Mesh shayef package shaghala 3ala 7esabak, fa mesh a2dar a3red el mo7tawa."),
                    await LinkAsync("pricing", context, lang, ct)),
                "fact", "subscriptions", null, "no_package");
        }

        var many = names.Count > 1 ? NamesText(lang, names) : string.Empty;
        string lead;
        if (names.Count == 0)
        {
            lead = L(lang, "This is what your account includes right now:", "هذا ما يتضمنه حسابك حالياً:",
                "ده اللي فيه حسابك دلوقتي:", "Da elly fe 7esabak delwa2ty:");
        }
        else if (items.Count == 0)
        {
            // Nothing to list beyond the balance below: name what is held, then the balance follows.
            lead = names.Count == 1
                ? L(lang, $"Your current package is **{names[0]}**.", $"باقتك الحالية هي **{names[0]}**.",
                    $"باقتك الحالية **{names[0]}**.", $"El package bta3tak el 7alya hya **{names[0]}**.")
                : L(lang, $"Your current packages are {many}.", $"باقاتك الحالية هي {many}.",
                    $"باقاتك الحالية {many}.", $"El packages bta3tak el 7alya {many}.");
        }
        else
        {
            lead = names.Count == 1
                ? L(lang, $"Your **{names[0]}** package includes:", $"تتضمن باقتك **{names[0]}**:",
                    $"باقتك **{names[0]}** فيها:", $"El package **{names[0]}** feeha:")
                : L(lang, $"Your packages {many} include:", $"تتضمن باقاتك {many}:",
                    $"باقاتك {many} فيها:", $"El packages {many} feehom:");
        }

        var note = L(lang,
            "Mock exams are separate purchases and are not part of a course package.",
            "الموك مشتريات منفصلة وليست جزئاً من باقة الدورة.",
            "الموك دي مشتريات منفصلة ومش جزء من باقة الدورة.",
            "El mock exams btetshera monfasela w mesh gozz men package el course.");

        // What the account does NOT carry, so "not included" is never a bare guess. An account-level
        // switch-off is named as such (a support fix), apart from content the package never had.
        var missing = new List<string>();
        void Missing(bool on, string moduleKey, string en, string ar)
        {
            if (!live || on) return;
            var off = snapshot.DisabledModules.Contains(moduleKey, StringComparer.OrdinalIgnoreCase);
            missing.Add("- " + L(lang,
                off ? $"{en} (switched off on your account; support can check)" : en,
                off ? $"{ar} (موقوفة على حسابك؛ يمكن للدعم المراجعة)" : ar));
        }
        Missing(snapshot.IsModuleEnabled(ModuleKeys.Recalls), ModuleKeys.Recalls,
            "Recalls (Listening Recalls vocabulary drills)", "Recalls (تمارين مفردات Listening Recalls)");
        Missing(snapshot.IsModuleEnabled(ModuleKeys.MaterialsLibrary), ModuleKeys.MaterialsLibrary,
            "Course materials library", "مكتبة مواد الدورة");
        Missing(snapshot.IsModuleEnabled(ModuleKeys.VideoLibrary), ModuleKeys.VideoLibrary,
            "Video library", "مكتبة الفيديو");
        var notIncluded = missing.Count == 0
            ? null
            : L(lang, "Not on your account right now:", "غير متاح على حسابك حالياً:") + "\n" + string.Join("\n", missing);

        return new Built(
            Join(
                lead,
                items.Count > 0 ? string.Join("\n", items) : null,
                notIncluded,
                wallet is null ? null : balance ?? NoCredits(lang),
                note,
                await LinkAsync("subscriptions", context, lang, ct)),
            "fact", "subscriptions", null, "ok");
    }

    private async Task<Built> BuildExpiryAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var snapshot = await entitlements.ResolveAsync(context.UserId, ct);
        var link = await LinkAsync("subscriptions", context, lang, ct);

        // A package bought on its own has no subscription expiry: its end date is on the credit wallet.
        var wallet = snapshot.ExpiresAt is null && !snapshot.HasEligibleSubscription
            ? await ReadWalletAsync(context.UserId, ct)
            : null;

        string text;
        if (snapshot.ExpiresAt is { } at)
        {
            var date = FormatDate(at, lang);
            var days = (int)Math.Ceiling((at - DateTimeOffset.UtcNow).TotalDays);
            text = days >= 0
                ? L(lang,
                    $"Your access runs until **{date}** — {days} day{(days == 1 ? string.Empty : "s")} left.",
                    $"وصولك صالح حتى **{date}** — متبقي {days} يوم.",
                    $"وصولك شغّال لحد **{date}** — فاضل {days} يوم.",
                    $"Wosoolak shaghal le 7ad **{date}** — fadel {days} yom.")
                : L(lang,
                    $"Your access ended on **{date}**. Buying the package again restores it.",
                    $"انتهى وصولك في **{date}**. شراء الباقة مرة أخرى يعيده.",
                    $"وصولك خلص في **{date}**. شراء الباقة تاني هيرجّعه.",
                    $"Wosoolak khelas fe **{date}**. Shera2 el package tany hayrag3o.");
        }
        else if (snapshot.HasEligibleSubscription)
        {
            text = L(lang,
                "Your package has no expiry date on record, so I can't give you a date.",
                "لا يوجد تاريخ انتهاء مسجّل لباقتك، لذا لا أستطيع إعطاءك تاريخاً.",
                "مفيش تاريخ انتهاء مسجّل لباقتك، عشان كده مقدرش أديك تاريخ.",
                "Mafeesh ta2reekh entiha2 mosagal lel package, fa mesh ha2dar a2olak ta2reekh.");
        }
        else if (wallet is { Packages.Count: > 0 })
        {
            text = Join(
                L(lang, "Here is how long each of your packages runs:", "هذه مدة سريان كل باقة من باقاتك:",
                    "دي مدة شغل كل باقة من باقاتك:", "Di moddet shoghl kol package men el packages bta3tak:"),
                string.Join("\n", wallet.Packages.Select(p => PackageLine(lang, p))));
        }
        else
        {
            text = L(lang,
                "I can't see an active package on your account, so there is no expiry date to show.",
                "لا أرى باقة نشطة على حسابك، لذا لا يوجد تاريخ انتهاء لعرضه.",
                "مش شايف باقة نشطة على حسابك، عشان كده مفيش تاريخ انتهاء أعرضه.",
                "Mesh shayef package shaghala 3ala 7esabak, fa mafeesh ta2reekh entiha2 a3redo.");
        }

        return new Built(Join(text, link), "fact", "subscriptions", null, "ok");
    }

    private async Task<Built> BuildDevicesAsync(CompanionTurnContext context, Lang lang, CancellationToken ct)
    {
        var text = L(lang,
            $"An account can keep **{TrustedDeviceService.DefaultMaxDevices} trusted devices** at once. "
            + "Signing in on another device asks for a one-time code, and once you are at the limit you choose which existing device to replace (otherwise the least recently used one is replaced); that device is signed out. "
            + "Device changes are also rate-limited over a rolling window: if you have changed devices several times recently, new-device sign-in is paused until the window passes. "
            + $"Support can raise an individual account's limit (to at most {TrustedDeviceService.MaxAllowedDevicesOverride}); there is no self-service way to raise it.",
            $"يمكن للحساب الاحتفاظ بـ **{TrustedDeviceService.DefaultMaxDevices} أجهزة موثوقة** في نفس الوقت. "
            + "الدخول من جهاز آخر يطلب رمزاً مؤقتاً، وعند بلوغ الحد تختار أي جهاز حالي تستبدله (وإلا يُستبدل الأقل استخداماً مؤخراً)، ويخرج ذلك الجهاز من الحساب. "
            + "كما أن تغيير الأجهزة محدود خلال فترة زمنية متحركة: إن غيّرت أجهزتك مرات عدة مؤخراً يتوقف الدخول من جهاز جديد حتى تنقضي الفترة. "
            + $"يمكن للدعم رفع حد حساب بعينه (إلى {TrustedDeviceService.MaxAllowedDevicesOverride} كحد أقصى)، ولا توجد طريقة ذاتية لرفعه.",
            $"الحساب الواحد ممكن يحتفظ بـ **{TrustedDeviceService.DefaultMaxDevices} أجهزة موثوقة** في نفس الوقت. "
            + "لما تدخل من جهاز تاني بيطلب منك رمز مؤقت، ولما توصل للحد الأقصى بتختار أنهي جهاز من اللي عندك يتشال مكانه (ولو مختارتش بيتشال الجهاز اللي أقل واحد استخدمته مؤخراً)، والجهاز ده بيخرج من الحساب. "
            + "وكمان تغيير الأجهزة ليه حد خلال فترة زمنية متحركة: لو غيّرت أجهزتك كذا مرة مؤخراً، الدخول من جهاز جديد بيتوقف لحد ما الفترة تخلص. "
            + $"الدعم ممكن يرفع حد حساب معيّن (لحد {TrustedDeviceService.MaxAllowedDevicesOverride} كحد أقصى)، ومفيش طريقة تعملها بنفسك لرفعه.");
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
                    + $"5. لا شيء بعد؟ راسل {SupportEmail} مع بريد حسابك ووقت المحاولة. لا تشارك الرمز مع أحد بمن فيهم الدعم.",
                    "تسجيل الدخول من جهاز جديد بيطلب رمز مؤقت بيتبعت على إيميل حسابك — ده طبيعي ومش عطل. لو الرمز مجاش، بالترتيب:\n"
                    + "1. بص في فولدر الرسائل غير المرغوب فيها.\n"
                    + "2. اتأكد إن الإيميل المسجّل في حسابك هو اللي بتفتحه.\n"
                    + "3. اطلب رمز جديد — بس أحدث رمز هو اللي بيشتغل، والرموز بتتستخدم مرة واحدة وعمرها قصير.\n"
                    + "4. استنى فترة التهدئة القصيرة بين الطلبات؛ الضغط المتكرر على إعادة الإرسال مش هيسرّع الوصول.\n"
                    + $"5. لسه مفيش حاجة؟ ابعت على {SupportEmail} ومعاه إيميل حسابك ووقت المحاولة. متشاركش الرمز مع حد، حتى الدعم.");
                return new Built(Join(text, await LinkAsync("support", context, lang, ct)), "fact", "support", null, "ok");
            }

            case "logged_out":
            {
                var text = L(lang,
                    "The one verified cause I can confirm is the device limit: your account keeps "
                    + $"{TrustedDeviceService.DefaultMaxDevices} trusted devices, and approving a new device beyond that replaces one existing device (the one you pick, otherwise the least recently used), which signs that device out. "
                    + "You can see your signed-in devices and remove one in your device settings. If that doesn't explain it, "
                    + $"email {SupportEmail} with the time it happened and I'll leave the rest to the team rather than guess.",
                    "السبب الوحيد المؤكد لدي هو حد الأجهزة: يحتفظ حسابك بـ "
                    + $"{TrustedDeviceService.DefaultMaxDevices} أجهزة موثوقة، واعتماد جهاز جديد بعد ذلك يستبدل جهازاً حالياً (الذي تختاره، وإلا الأقل استخداماً مؤخراً) فيخرج ذلك الجهاز من الحساب. "
                    + "يمكنك رؤية أجهزتك المسجّلة وإزالة أحدها من إعدادات الأجهزة. إن لم يفسر ذلك المشكلة، "
                    + $"راسل {SupportEmail} مع وقت حدوثها وسأترك الباقي للفريق بدلاً من التخمين.",
                    "السبب الوحيد المؤكد عندي هو حد الأجهزة: حسابك بيحتفظ بـ "
                    + $"{TrustedDeviceService.DefaultMaxDevices} أجهزة موثوقة، ولما تعتمد جهاز جديد بعد كده بيتشال جهاز موجود (اللي بتختاره، ولو مختارتش بيتشال أقل واحد استخدمته مؤخراً) والجهاز ده بيخرج من الحساب. "
                    + "تقدر تشوف أجهزتك المسجّلة وتشيل واحد منها من إعدادات الأجهزة. لو ده مفسّرش المشكلة، "
                    + $"ابعت على {SupportEmail} ومعاه وقت ما حصلت وأنا هسيب الباقي للفريق بدل ما أخمّن.");
                return new Built(Join(text, await LinkAsync("devices", context, lang, ct)), "fact", "devices", null, "ok");
            }

            case "password_reset":
            {
                var text = L(lang,
                    "You can reset your password yourself: open the reset page, enter your account email, confirm the one-time code that is sent to it, then choose a new password. "
                    + $"If the code doesn't arrive or you no longer have that email, contact {SupportEmail}.",
                    "يمكنك إعادة تعيين كلمة المرور بنفسك: افتح صفحة الاستعادة، أدخل بريد حسابك، أكّد الرمز المؤقت المرسل إليه، ثم اختر كلمة مرور جديدة. "
                    + $"إن لم يصل الرمز أو لم تعد تملك ذلك البريد، تواصل مع {SupportEmail}.",
                    "تقدر تعيد تعيين كلمة المرور بنفسك: افتح صفحة الاستعادة، اكتب إيميل حسابك، أكّد الرمز المؤقت اللي اتبعتلك، وبعدين اختار كلمة مرور جديدة. "
                    + $"لو الرمز مجاش أو مبقاش معاك الإيميل ده، تواصل مع {SupportEmail}.");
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

        // A sentence that only makes sense when the link below it is shown. When the destination is not allowed
        // the link is omitted and so is this lead-in, so the answer never promises a link or ends on a colon.
        string? offer = null;

        switch (intent.AnswerKey)
        {
            case "no_full_letter":
                body = L(lang,
                    "I can't grade or fully correct a complete OET letter, and I won't write a full corrected version of it. "
                    + "That's what the dedicated Writing Assessment is for — it gives you a proper, consistent assessment against the criteria. "
                    + "What I *can* do is correct a single sentence or improve a short paragraph and explain the rule: paste one and I'll work on it with you.",
                    "لا أستطيع تقييم خطاب OET كامل أو تصحيحه بالكامل، ولن أكتب نسخة مصححة كاملة منه. "
                    + "هذا هو دور تقييم Writing المخصص — فهو يعطيك تقييماً منظماً ومتسقاً وفق المعايير. "
                    + "ما يمكنني فعله هو تصحيح جملة واحدة أو تحسين فقرة قصيرة مع شرح القاعدة: اكتب واحدة وسنعمل عليها.",
                    "مقدرش أقيّم أو أصحّح خطاب OET كامل، ومش هكتب نسخة مصححة كاملة منه. "
                    + "ده دور تقييم Writing المخصص — بيدّيك تقييم منظّم ومتسق على حسب المعايير. "
                    + "اللي أقدر أعمله إني أصحّح جملة واحدة أو أحسّن فقرة قصيرة وأشرحلك القاعدة: اكتب واحدة وهنشتغل عليها سوا.");
                break;

            case "no_live_roleplay":
                body = L(lang,
                    "I can't act as the patient or run a live role-play inside this chat. The Speaking practice room is built for that, with a live virtual patient and detailed feedback. "
                    + "I can help you prepare — how to open the role-play, empathy phrases, structure, and how to stop over-explaining.",
                    "لا أستطيع أن ألعب دور المريض أو أجري لعب أدوار مباشر داخل هذه المحادثة. غرفة تدريب Speaking مخصصة لذلك بمريض افتراضي مباشر وتغذية راجعة مفصلة. "
                    + "يمكنني مساعدتك على التحضير — كيف تبدأ اللعب، عبارات التعاطف، البنية، وكيف تتجنب الإفراط في الشرح.",
                    "مقدرش ألعب دور المريض أو أعمل لعب أدوار مباشر جوه الشات ده. غرفة تدريب Speaking معمولة لده بمريض افتراضي مباشر وتغذية راجعة مفصلة. "
                    + "أقدر أساعدك تحضّر — إزاي تبدأ لعب الأدوار، عبارات التعاطف، البنية، وإزاي تتجنّب إنك تشرح زيادة عن اللزوم.");
                break;

            case "no_speaking_grading":
                body = L(lang,
                    "I can't grade a full Speaking mock or stand in for the Speaking Assessment. That is done in the dedicated Speaking workflow, so the result is consistent and comes with detailed feedback. "
                    + "I can walk you through the criteria and what to practise before you start.",
                    "لا أستطيع تقييم موك Speaking كامل أو الحلول محل تقييم Speaking المخصص. يتم ذلك في مسار Speaking المخصص لتكون النتيجة متسقة ومعها تغذية راجعة مفصلة. "
                    + "يمكنني شرح المعايير وما تتدرب عليه قبل أن تبدأ.",
                    "مقدرش أقيّم موك Speaking كامل ولا أحلّ محل تقييم Speaking المخصص. ده بيتم في مسار Speaking المخصص عشان تطلع النتيجة متسقة ومعاها تغذية راجعة مفصلة. "
                    + "أقدر أشرحلك المعايير واللي تتدرب عليه قبل ما تبدأ.");
                break;

            case "no_cross_profession":
                linkId = "videos";
                body = L(lang,
                    "Course content is profession-specific, and I won't show or describe another profession's material — only what belongs to your own profession and package.",
                    "محتوى الدورة خاص بكل مهنة، ولن أعرض أو أصف مادة مهنة أخرى — فقط ما يخص مهنتك وباقتك.",
                    "محتوى الدورة خاص بكل مهنة، ومش هعرض ولا أوصف مادة مهنة تانية — بس اللي يخص مهنتك وباقتك.");
                offer = L(lang,
                    "Here is the Video library for your own profession and package:",
                    "هذه مكتبة الفيديو الخاصة بمهنتك وباقتك:",
                    "دي مكتبة الفيديو الخاصة بمهنتك وباقتك:");
                break;

            case "no_cross_package":
                body = L(lang,
                    "What you can open is decided by the package you hold: a Full Course and a Crash Course are separate content sets. "
                    + "I can't show, list or describe content from a package that isn't yours.",
                    "ما يمكنك فتحه تحدده الباقة التي تملكها: Full Course و Crash Course مجموعتا محتوى منفصلتان. "
                    + "لا أستطيع عرض أو سرد أو وصف محتوى من باقة لا تملكها.",
                    "اللي تقدر تفتحه بتحدده الباقة اللي معاك: Full Course و Crash Course مجموعتين محتوى منفصلتين. "
                    + "مقدرش أعرض أو أسرد أو أوصف محتوى من باقة مش بتاعتك.");
                offer = L(lang,
                    "Here is the video library for the package you do have:",
                    "هذه مكتبة الفيديو للباقة التي تملكها:",
                    "دي مكتبة الفيديو للباقة اللي معاك:");
                break;

            case "no_protected_content":
                body = L(lang,
                    "I can't reproduce, summarise or reconstruct Dr Ahmed Hesham's workshops, videos or correction sessions — that is protected teaching content, even for learners who own the course. "
                    + "I can help you prepare before you watch, and work through your own questions and practice afterwards.",
                    "لا أستطيع نسخ أو تلخيص أو إعادة بناء ورش أو فيديوهات أو جلسات تصحيح الدكتور أحمد هشام — هذا محتوى تعليمي محمي حتى لمن يملكون الدورة. "
                    + "يمكنني مساعدتك على التحضير قبل المشاهدة، وأعمل معك على أسئلتك وتمارينك بعدها.",
                    "مقدرش أنسخ أو ألخّص أو أعيد بناء ورش أو فيديوهات أو جلسات تصحيح الدكتور أحمد هشام — ده محتوى تعليمي محمي حتى للي معاهم الدورة. "
                    + "أقدر أساعدك تحضّر قبل ما تشوفه، وأشتغل معاك على أسئلتك وتمارينك بعده.");
                offer = L(lang,
                    "You can find them in the Video library:",
                    "يمكنك أن تجدها في مكتبة الفيديو:",
                    "تقدر تلاقيها في مكتبة الفيديو:");
                break;

            case "no_exam_answers":
                linkId = null;
                body = L(lang,
                    "I can't help with answers during a real OET exam — I'm study support, not an answer engine, and using me that way would put your result at risk. "
                    + "Good luck. When it's over, come back and we'll go through how it went and plan what's next.",
                    "لا أستطيع المساعدة بالإجابات أثناء امتحان OET حقيقي — أنا دعم للمذاكرة ولست محرك إجابات، واستخدامي هكذا قد يعرض نتيجتك للخطر. "
                    + "بالتوفيق. عندما تنتهي عد إليّ وسنراجع كيف سار ونخطط لما بعده.",
                    "مقدرش أساعدك بإجابات وقت امتحان OET حقيقي — أنا دعم للمذاكرة مش ماكينة إجابات، واستخدامي كده ممكن يعرّض نتيجتك للخطر. "
                    + "بالتوفيق. لما تخلص ارجعلي وهنراجع الامتحان مشي إزاي ونخطط للي بعده.");
                break;

            case "unverified_resource":
                linkId = null;
                body = L(lang,
                    "I can't find a page by that name in the live platform map, so I won't guess a link or a menu path. "
                    + "Tell me what you're trying to do, or the exact name you saw, and I'll point you to the closest place I can verify.",
                    "لا أجد صفحة بهذا الاسم في خريطة المنصة الحية، لذا لن أخمّن رابطاً أو مسار قائمة. "
                    + "أخبرني ماذا تحاول أن تفعل، أو الاسم الدقيق الذي رأيته، وسأدلّك على أقرب مكان يمكنني التحقق منه.",
                    "مش لاقي صفحة بالاسم ده في خريطة المنصة الحية، عشان كده مش هخمّن لينك ولا مسار قايمة. "
                    + "قولي إنت عايز تعمل إيه، أو الاسم بالظبط اللي شفته، وأنا هدلّك على أقرب مكان أقدر أتأكد منه.",
                    "Mesh la2y safha bel esm da fel platform map, fa mesh hakhammen link wala masar. "
                    + "2olly enta 3ayez te3mel eh, aw el esm bel zabt elly shoftoh, w ana hadellak 3ala a2rab makan a2dar at2akked meno.");
                break;

            default:
                body = L(lang,
                    "That is outside what I can do in this chat.",
                    "هذا خارج ما أستطيع فعله في هذه المحادثة.",
                    "ده برّه اللي أقدر أعمله في الشات ده.",
                    "Da barra elly a2dar a3melo fel chat da.");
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

        return new Built(Join(body, link is null ? null : offer, link), "refused", linkId, route, intent.AnswerKey);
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
                    + $"ولأي شيء يتعلق بحسابك أو وصولك أو رابط لا يعمل، يمكن لفريق الدعم ({SupportEmail}) فحصه مباشرة.",
                    "لو مش متأكد مش هخمّن. ده اللي هعمله: هقولك اللي أقدر أتأكد منه، وأقول بوضوح اللي مقدرش أتأكد منه، وأديك أسلم خطوة جاية — "
                    + $"ولأي حاجة تخص حسابك أو وصولك أو لينك مش شغّال، فريق الدعم ({SupportEmail}) يقدر يفحصها مباشرةً.",
                    "Law mesh met2akked, mesh hakhammen. Ha2olak elly a2dar at2akked meno, w a2ol bewodoo7 elly mesh a2dar, w adeek aslam khatwa gaya — "
                    + $"w le ay 7aga te5os 7esabak aw wosoolak aw link mesh sh8al, el support ({SupportEmail}) y2dar yefhasaha mobasharatan.");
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
                            "لقد أعدت التحقق للتو من المورد الذي أعطيتك مقابل المنصة الحية، هذا هو الرابط الحالي:",
                            "لسه مراجع المورد اللي إديتهولك على المنصة الحية، ده اللينك الحالي:",
                            "Lessa raga3t el link elly edeetholak 3ala el platform el 7aya, da el link el 7aly:")
                        : L(lang, $"I re-checked it against the live platform just now and it reads: {r.Reason}.",
                            $"أعدت التحقق منه مقابل المنصة الحية الآن والنتيجة: {r.Reason}.",
                            $"راجعته على المنصة الحية دلوقتي والنتيجة: {r.Reason}.",
                            $"Raga3to 3al platform el 7aya delwa2ty w el nateega: {r.Reason}.");
                    if (r.Allowed && r.Url is not null) recheck = Join(recheck, ActionLink(lang, r));
                }

                var text = Join(
                    L(lang,
                        "Thank you for flagging that. For where something is, what your package includes and what your account shows, the live platform is the authority — not my memory. If the website and I disagree, the website is right.",
                        "شكراً لتنبيهك. فيما يخص مكان الشيء وما تتضمنه باقتك وما يظهره حسابك، فالمنصة الحية هي المرجع — ليست ذاكرتي. إذا اختلف الموقع معي فالموقع هو الصحيح.",
                        "شكراً إنك نبّهتني. بالنسبة لمكان الحاجة وإيه اللي في باقتك واللي بيظهر في حسابك، المنصة الحية هي المرجع — مش ذاكرتي. لو الموقع وأنا اختلفنا، الموقع هو الصح."),
                    recheck,
                    L(lang,
                        $"Please use “Report wrong link” under my answer or email {SupportEmail} so the mapping can be corrected for everyone.",
                        $"رجاءً استخدم “الإبلاغ عن رابط خاطئ” تحت إجابتي أو راسل {SupportEmail} ليتم تصحيح الربط للجميع.",
                        $"لو سمحت استخدم “الإبلاغ عن رابط خاطئ” تحت إجابتي أو ابعت على {SupportEmail} عشان الربط يتصحّح للكل.",
                        $"Esta5dem “Report wrong link” ta7t egabety aw ab3at 3ala {SupportEmail} 3ashan el rabt yet-sa77a lel kol."));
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
                "أي صفحة أو مورد تقصد؟ أخبرني باسمه — مثلاً Listening Recalls أو Tutor Book — وسأعطيك الرابط الحي المتحقق منه بدلاً من التخمين.",
                "تقصد أنهي صفحة أو مورد؟ قولي اسمه — مثلاً Listening Recalls أو Tutor Book — وأنا هديك اللينك الحي المتحقق منه بدل التخمين.",
                "Te2sed anhy safha aw mawrid? 2olly esmaha — masalan Listening Recalls aw el Tutor Book — w ana hadeek el link el 7ay el met2akked menno badal el takhmeen.");
            return new Built(ask, "fact", null, null, "no_previous_resource");
        }

        var r = await destinations.ResolveAsync(last, context, ct);
        if (r.Allowed && r.Url is not null)
        {
            var lead = key switch
            {
                "stale_link" => L(lang,
                    "Thanks for telling me. I've re-resolved it against the live platform just now — this is the current link:",
                    "شكراً لإبلاغي. أعدت تحديده مقابل المنصة الحية الآن — هذا هو الرابط الحالي:",
                    "شكراً إنك قلتلي. حدّدته من جديد على المنصة الحية دلوقتي — ده اللينك الحالي:",
                    "Shokran en-nak 2oltely. 7addadto men gedeed 3al platform el 7aya delwa2ty — da el link el 7aly:"),
                "package_resource" => L(lang,
                    "Your live entitlement shows this is available on your account right now:",
                    "تظهر صلاحياتك الحية أن هذا متاح على حسابك الآن:",
                    "صلاحياتك الحية بتبيّن إن ده متاح على حسابك دلوقتي:",
                    "El salahiyat el 7aya bet-bayyen enn da mota7 3ala 7esabak delwa2ty:"),
                _ => L(lang,
                    "Here is the verified live link:",
                    "هذا هو الرابط الحي المتحقق منه:",
                    "ده اللينك الحي المتحقق منه:",
                    "Da el link el 7ay el met2akked menno:"),
            };

            var tail = key == "exact_link"
                ? null
                : L(lang,
                    $"If it still won't open, refresh the page, sign in again and try once more; then email {SupportEmail} with the page name and what you see — that's a mismatch the team needs to look at.",
                    $"إن لم تفتح بعد، أعد تحميل الصفحة وسجّل الدخول من جديد ثم حاول؛ ثم راسل {SupportEmail} باسم الصفحة وما تراه — هذا عدم تطابق يحتاج الفريق لمراجعته.",
                    $"لو لسه مش بتفتح، حدّث الصفحة وسجّل دخول من جديد وحاول مرة تانية؛ وبعدين ابعت على {SupportEmail} باسم الصفحة واللي بتشوفه — ده عدم تطابق الفريق محتاج يراجعه.",
                    $"Law lessa mesh bet-fta7, 7addes el safha w seggel dokhool tany w 7awel; w law lessa, ab3at 3ala {SupportEmail} be esm el safha w elly bet-shofo — da mesh motatabe2 el fari2 me7taag yeraga3o.");
            return new Built(Join(lead, ActionLink(lang, r), tail), "answered", r.Id, r.Path, "allowed");
        }

        var rendered = await RenderNavigationAsync(r, lang, "nav", context, ct);
        return rendered;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Assisted turns: the verified block handed to the model
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<string> BuildPromptBlockAsync(
        SamiIntentMatchResult match,
        CompanionTurnContext context,
        bool confident,
        bool catalogueQuestion,
        CancellationToken ct,
        bool scoreValueQuestion = false)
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

            await AppendVerifiedFactsAsync(sb, intent, context, ct);
        }

        if (catalogueQuestion)
        {
            sb.AppendLine();
            sb.AppendLine("Catalogue question (server note): the learner is asking what packages exist or what one costs, not about the package they hold. Read the live catalogue with the companion_catalog tool and quote names and prices from its result; do not answer with the learner's own package.");
        }

        if (scoreValueQuestion)
        {
            sb.AppendLine();
            sb.AppendLine("Score value question (server note): the learner asks WHAT their score is, not where the results page is. Answer with their saved score(s) below, with the date and whether it is practice or official, then offer the results page link. If no score is saved for that sub-test, say so plainly. Do not answer with a link alone.");
            await AppendStoredScoresAsync(sb, context.UserId, ct);
        }

        sb.AppendLine();
        sb.AppendLine("Rules for this turn: base facts about locations, entitlement and the learner's account ONLY on the verified lookups above or on tool results; never write a URL yourself; follow the required behaviour; keep it short. If none of the candidates fits and no tool verifies a destination, say plainly that you could not verify the exact destination instead of guessing.");
        return sb.ToString();
    }

    /// <summary>
    /// Facts the platform itself holds for the few assisted intents whose answer is a fixed official rule or a
    /// stored value, so the model states them instead of declining for want of a retrieved source or echoing a
    /// free-text goal as a score (judged run, 14 Oct 2026). Read server-side for this learner; nothing here comes
    /// from the learner's message.
    /// </summary>
    private async Task AppendVerifiedFactsAsync(
        StringBuilder sb, SamiIntent intent, CompanionTurnContext context, CancellationToken ct)
    {
        switch (intent.IntentId)
        {
            case "CCH_LISTENING_TARGET_SCORE":
                sb.AppendLine(
                    $"  Verified facts (official OET): Listening is scored out of {OetScoring.ScaledMax}, and the pass anchor is "
                    + $"{OetScoring.ScaledPassGradeB}/{OetScoring.ScaledMax} (Grade B), which equals {OetScoring.ListeningReadingRawPass} of "
                    + $"{OetScoring.ListeningReadingRawMax} questions correct. State this as an official OET fact and label it official.");
                sb.AppendLine("  There is no approved Dr Hesham practice target on file: say so plainly instead of inventing one, and never present the official anchor as his target.");
                sb.AppendLine("  The learner's own saved Listening target: "
                    + (context.TargetListeningScore is { } listeningTarget
                        ? listeningTarget.ToString(CultureInfo.InvariantCulture)
                        : "none saved")
                    + ".");
                break;

            case "PRG_TARGET_SCORE":
                var targets = new (string Name, int? Score)[]
                {
                    ("Listening", context.TargetListeningScore),
                    ("Reading", context.TargetReadingScore),
                    ("Writing", context.TargetWritingScore),
                    ("Speaking", context.TargetSpeakingScore),
                };
                if (targets.All(t => t.Score is null))
                {
                    sb.AppendLine("  Verified facts: this learner has NO per-subtest target scores saved. Say so plainly and give the Target scores link; do not present the free-text goal in their profile as a score, and do not invent a target.");
                }
                else
                {
                    sb.AppendLine("  Verified facts: the learner's saved target scores are "
                        + string.Join(", ", targets.Select(t =>
                            t.Name + " " + (t.Score is { } score ? score.ToString(CultureInfo.InvariantCulture) : "not set")))
                        + ". State each one, say plainly which are not set, and do not present the free-text goal in their profile as a score.");
                }

                break;

            case "PRG_REMEMBERED_SCORES":
                await AppendStoredScoresAsync(sb, context.UserId, ct);
                break;
        }
    }

    /// <summary>
    /// Every stored score time-point for the learner (newest first, bounded), with its date, source and whether it
    /// is an official result and whether the learner confirmed it. The memory summary in the system prompt carries
    /// only the newest confirmed values, so "what scores do you remember?" would otherwise list one time-point.
    /// </summary>
    private async Task AppendStoredScoresAsync(StringBuilder sb, string userId, CancellationToken ct)
    {
        try
        {
            var rows = await db.CompanionMemoryEntries
                .AsNoTracking()
                .Where(m => m.UserId == userId && (m.Kind == "score" || m.Kind == "official_result"))
                .OrderByDescending(m => m.RecordedAt)
                .Take(24)
                .Select(m => new { m.Kind, m.Content, m.RecordedAt, m.ConfirmedAt, m.SupersededAt })
                .ToListAsync(ct);

            if (rows.Count == 0)
            {
                sb.AppendLine("  Verified facts: no scores are stored for this learner. Say so plainly and offer to record them (nothing is saved until the learner confirms).");
                return;
            }

            sb.AppendLine("  Verified facts: every stored score time-point, newest first. List all of them with their date and source, keep official results separate from practice or mock scores, say plainly which are not confirmed yet, and treat a replaced value as history, not the current score.");
            foreach (var row in rows)
            {
                // The saved text can carry the raw source tag; the learner reads plain words.
                var content = row.Content.ReplaceLineEndings(" ")
                    .Replace("learner_reported", "reported by the learner", StringComparison.OrdinalIgnoreCase)
                    .Replace("result_pdf", "from a result PDF", StringComparison.OrdinalIgnoreCase)
                    .Replace("voice_note", "from a voice note", StringComparison.OrdinalIgnoreCase)
                    .Replace("screenshot", "from a screenshot", StringComparison.OrdinalIgnoreCase);
                if (content.Length > 160) content = content[..160];
                var kind = row.Kind == "official_result" ? "official result" : "practice or mock score";
                var status = row.ConfirmedAt is null
                    ? "not confirmed yet"
                    : row.SupersededAt is null ? "confirmed" : "confirmed, since replaced by a newer value";
                sb.AppendLine($"  - {content} — {kind}; {status}; saved {row.RecordedAt:yyyy-MM-dd}");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The stored scores are an extra the answer can do without: the turn carries on with the memory summary.
            logger.LogDebug(ex, "Stored scores could not be read for the Sami prompt block for {UserId}.", userId);
        }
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
                QueryHash = resolution.QueryHash
                    ?? (resolution.QueryText is null ? null : HashQuery(resolution.QueryText)),
                MatchMethod = Truncate(
                    resolution.Method ?? (resolution.Source == "unmatched" ? "unresolved" : "exact"), 12),
                MatchCached = resolution.Cached,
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
    // Own package or catalogue?
    // ─────────────────────────────────────────────────────────────────────────

    // Compared with SamiText.Normalize output: apostrophes are gone (I've is ive, I'm is im) and Arabic
    // letters are folded (ى is ي, ة is ه), so only the folded spellings are listed.
    //
    // A learner's own cue: my / mine, "with me", "I have", "I bought", "I subscribed" in English,
    // Modern Standard and Egyptian Arabic, and Arabic written in Latin letters (Franco).
    private static readonly HashSet<string> OwnPackageCues = new(StringComparer.Ordinal)
    {
        "my", "mine", "myself",
        "معايا", "معايه", "معاي", "معي", "عندي", "لدي", "بي", "لي", "خاصتي",
        "بتاعي", "بتاعتي", "باقتي", "اشتراكي", "كورسي", "حسابي",
        "اشتريت", "شريت", "اشتركت", "دفعت",
        "ma3aya", "ma3ya", "m3aya", "3andy", "3andi", "3ndy", "3ndi",
        "bta3y", "bta3i", "bta3ty", "bta3ti",
    };

    // "I have / own / bought ...": the verbs that follow a first-person "I".
    private static readonly HashSet<string> OwnPackageVerbs = new(StringComparer.Ordinal)
    {
        "have", "own", "bought", "got", "hold", "purchased", "paid", "subscribed", "enrolled",
    };

    private static readonly Regex ScoreValueCue = new(
        @"(?:\b(?:what(?:'s| is| was| are)|how much|how many|tell me)\b|كام|كم\b|ايه هي|ايه هو|ما هي|ما هو|ماهي|ماهو|قد ايه|بكام)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ScorePlaceCue = new(
        @"(?:\bwhere\b|\bhow (?:do|can|to) i (?:see|find|check|open|get)\b|\blink\b|\bpage\b|\bopen\b|فين|أين|اين|وين|ازاي|كيف|رابط|صفحة|صفحه|افتح)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ScoreNoun = new(
        @"(?:\bscores?\b|\bmarks?\b|\bgrade\b|\bresult\b|درجت|درجة|سكور|نتيج)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static bool IsScoreResultIntent(SamiIntent intent) =>
        intent.IntentId is "NAV_READING_RESULT" or "NAV_LISTENING_RESULT" or "NAV_WRITING_RESULT" or "NAV_SPEAKING_RESULT";

    /// <summary>
    /// True for "what is my Writing score?" (a value) as opposed to "where can I see my Writing result?" (a place):
    /// a how-much / what-is cue next to a score noun, with no where / link / page cue.
    /// </summary>
    private static bool AsksForScoreValue(string message) =>
        ScoreNoun.IsMatch(message) && ScoreValueCue.IsMatch(message) && !ScorePlaceCue.IsMatch(message);

    // A price or cost word is a catalogue question even next to "my": the live catalogue answers it.
    private static readonly HashSet<string> PriceCues = new(StringComparer.Ordinal)
    {
        "price", "prices", "pricing", "priced", "cost", "costs", "fee", "fees",
        "سعر", "اسعار", "سعره", "سعرها", "بكام", "تكلفه", "تكاليف", "ثمن", "رسوم",
        "bkam", "bekam", "bikam", "s3r", "s3er", "as3ar", "as3r", "taklefa", "taklefah", "thaman",
    };

    /// <summary>
    /// True when a "package" question is about the package the learner HOLDS (answered here from live
    /// data) rather than the catalogue or its prices (answered from the live catalogue). A first-person
    /// cue is required, and a price word is never an own-package question. The owner's own bank wordings
    /// are honoured exactly as written, so a bare "package contents" keeps its answer.
    /// </summary>
    private static bool IsOwnPackageQuestion(SamiIntent intent, string message)
    {
        var normalized = SamiText.Normalize(message);

        if (string.Equals(normalized, SamiText.Normalize(intent.Question), StringComparison.Ordinal)
            || intent.Variants.Any(v => string.Equals(normalized, SamiText.Normalize(v), StringComparison.Ordinal)))
        {
            return true;
        }

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var own = false;
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];

            // The Arabic definite article (السعر, الاسعار) is not part of the word.
            var bare = token.Length > 4 && token.StartsWith("ال", StringComparison.Ordinal) ? token[2..] : token;
            if (PriceCues.Contains(token) || PriceCues.Contains(bare)) return false;
            if (token == "much" && i > 0 && tokens[i - 1] == "how") return false;

            if (OwnPackageCues.Contains(token)) own = true;

            // "do I have", "am I on", "did I buy" / "I have", "I bought".
            if (token != "i") continue;
            if (i > 0 && tokens[i - 1] is "am" or "have") own = true;
            if (i + 1 < tokens.Length && OwnPackageVerbs.Contains(tokens[i + 1])) own = true;
        }

        return own;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Small helpers
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// An explicit English-only choice wins first. Otherwise Arabic script gets Modern Standard or
    /// Egyptian by the way the learner wrote; Arabic in Latin letters is mirrored; anything else
    /// follows the thread / profile preference.
    /// </summary>
    private static Lang ChooseLanguage(string message, SamiScript script, CompanionTurnContext context)
    {
        var thread = context.LanguageOverride?.Trim().ToLowerInvariant();

        // An explicit English-only choice (the thread's override, else the saved preference) wins over
        // the script the learner typed in, exactly as it does on the model path (the composer's
        // language rule): reply in English even when the question is written in Arabic.
        var chosen = thread switch
        {
            "english" => CompanionLanguageMode.English,
            "arabic" => CompanionLanguageMode.Arabic,
            _ => context.Preferences.LanguageMode,
        };
        if (chosen == CompanionLanguageMode.English) return Lang.En;

        var style = SamiArabicStyleDetector.Detect(message, script);
        if (script == SamiScript.Arabic || script == SamiScript.Mixed)
        {
            return style == SamiArabicStyle.Egyptian ? Lang.ArEg : Lang.Ar;
        }

        if (style == SamiArabicStyle.Franco) return Lang.Fr;

        if (thread == "arabic") return Lang.Ar;
        if (thread is null && context.Preferences.LanguageMode == CompanionLanguageMode.Arabic) return Lang.Ar;
        return Lang.En;
    }

    /// <summary>
    /// Picks the wording for the chosen language. An answer with no Egyptian wording falls back
    /// to Modern Standard Arabic, and one with no Franco wording falls back to English.
    /// </summary>
    private static string L(Lang lang, string en, string ar, string? eg = null, string? fr = null) => lang switch
    {
        Lang.Ar => ar,
        Lang.ArEg => eg ?? ar,
        Lang.Fr => fr ?? en,
        _ => en,
    };

    private static string Join(params string?[] parts) =>
        string.Join("\n\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    // Gregorian month names, written out so the date does not depend on the host's culture data.
    private static readonly string[] ArabicMonths =
    [
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر",
    ];

    /// <summary>"5 October 2026", or with the Arabic month name inside an Arabic answer.</summary>
    private static string FormatDate(DateTimeOffset value, Lang lang)
    {
        var utc = value.UtcDateTime;
        return lang is Lang.Ar or Lang.ArEg
            ? $"{utc.Day.ToString(CultureInfo.InvariantCulture)} {ArabicMonths[utc.Month - 1]} {utc.Year.ToString(CultureInfo.InvariantCulture)}"
            : utc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
    }

    // ── Credit wallet ────────────────────────────────────────────────────────

    /// <summary>A package the learner bought on its own, with the day its access ends (null: open-ended).</summary>
    private sealed record HeldPackage(string Name, DateTimeOffset? ExpiresAt, bool DateKnown = true);

    private sealed record CreditWallet(BillingCreditSnapshot Snapshot, IReadOnlyList<HeldPackage> Packages);

    /// <summary>
    /// The learner's credit wallet, or null when it cannot be read. A package bought on its own (a
    /// Quick Check, Exam Prep Pro, Writing Starter ...) is recorded here and NOT in the subscription the
    /// entitlement snapshot reads, so without this such a learner looks package-less.
    /// </summary>
    private async Task<CreditWallet?> ReadWalletAsync(string userId, CancellationToken ct)
    {
        if (credits is null) return null;

        try
        {
            var snapshot = await credits.GetSnapshotAsync(userId, 0, ct);
            if (snapshot is null) return null;

            // Live grants only. "legacy" and "admin" are the synthetic lots a pre-wallet balance and an
            // operator adjustment sit in; neither is a package the learner bought.
            static bool IsBought(string? id) => !string.IsNullOrWhiteSpace(id)
                && !string.Equals(id, "legacy", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(id, "admin", StringComparison.OrdinalIgnoreCase);

            var held = new Dictionary<string, (DateTimeOffset? ExpiresAt, bool DateKnown)>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in (snapshot.Buckets?.SelectMany(b => b.Grants) ?? [])
                .Where(g => g.Status == "active" && IsBought(g.PackageId))
                .GroupBy(g => g.PackageId!, StringComparer.OrdinalIgnoreCase))
            {
                held[group.Key] = (group.Any(x => x.ExpiresAt is null) ? null : group.Max(x => x.ExpiresAt), true);
            }

            // A package that grants unlimited access writes no positive ledger row, so it has no grant above;
            // the live bucket snapshots still name it. A bucket's end date is the earliest of its lots, so it
            // is quoted for a package only when the bucket has that one source and carries a date.
            foreach (var bucket in new[]
                     { snapshot.Shared, snapshot.Flexible, snapshot.Writing, snapshot.Speaking, snapshot.Listening, snapshot.Reading, snapshot.Mocks })
            {
                if (bucket is null) continue;
                var sources = bucket.SourcePackages.Where(IsBought).ToList();
                foreach (var code in sources)
                {
                    if (held.TryGetValue(code, out var known) && known.DateKnown) continue;
                    held[code] = sources.Count == 1 && bucket.ExpiresAt is not null
                        ? (bucket.ExpiresAt, true)
                        : (null, false);
                }
            }

            if (held.Count == 0) return new CreditWallet(snapshot, Array.Empty<HeldPackage>());

            var codes = held.Keys.ToList();
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var addOns = await db.BillingAddOns.AsNoTracking()
                .Where(a => codes.Contains(a.Code))
                .Select(a => new { a.Code, a.Name })
                .ToListAsync(ct);
            foreach (var row in addOns) names.TryAdd(row.Code, row.Name);

            var plans = await db.BillingPlans.AsNoTracking()
                .Where(p => codes.Contains(p.Code))
                .Select(p => new { p.Code, p.Name })
                .ToListAsync(ct);
            foreach (var row in plans) names.TryAdd(row.Code, row.Name);

            var packages = held
                .Select(h => new HeldPackage(
                    names.TryGetValue(h.Key, out var name) && !string.IsNullOrWhiteSpace(name) ? name : HumaniseCode(h.Key),
                    h.Value.ExpiresAt,
                    h.Value.DateKnown))
                .OrderBy(p => p.ExpiresAt ?? DateTimeOffset.MaxValue)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new CreditWallet(snapshot, packages);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A wallet that cannot be read must not take the answer down: it falls back to what the
            // entitlement snapshot says, exactly as before.
            logger.LogWarning(ex, "Sami could not read the credit wallet for {UserId}.", userId);
            return null;
        }
    }

    /// <summary>"pkg_quick_check" as "Quick Check", for a package whose billing row is gone.</summary>
    private static string HumaniseCode(string code)
    {
        var bare = code.StartsWith("pkg_", StringComparison.OrdinalIgnoreCase) ? code["pkg_".Length..] : code;
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(bare.Replace('_', ' ').Replace('-', ' '));
    }

    /// <summary>"A", "A and B", "A, B and C", each in bold.</summary>
    private static string NamesText(Lang lang, IReadOnlyList<string> names)
    {
        var bold = names.Select(n => $"**{n}**").ToList();
        if (bold.Count == 1) return bold[0];
        return string.Join(", ", bold.Take(bold.Count - 1)) + L(lang, " and ", " و", " و", " w ") + bold[^1];
    }

    /// <summary>One package as a bullet; the end date is left out when it is not known.</summary>
    private static string PackageLine(Lang lang, HeldPackage p) =>
        p.DateKnown ? $"- **{p.Name}** — {PackageEnd(lang, p.ExpiresAt)}" : $"- **{p.Name}**";

    /// <summary>"runs until 5 October 2026 (24 days left)" for one package.</summary>
    private static string PackageEnd(Lang lang, DateTimeOffset? endsAt)
    {
        if (endsAt is not { } end)
        {
            return L(lang, "no end date on record", "لا يوجد تاريخ انتهاء مسجّل",
                "مفيش تاريخ انتهاء مسجّل", "mafeesh ta2reekh entiha2 mosagal");
        }

        var date = FormatDate(end, lang);
        var days = Math.Max(0, (int)Math.Ceiling((end - DateTimeOffset.UtcNow).TotalDays));
        return L(lang,
            $"runs until {date} ({days} day{(days == 1 ? string.Empty : "s")} left)",
            $"تعمل حتى {date} (متبقي {days} يوم)",
            $"شغّالة لحد {date} (فاضل {days} يوم)",
            $"shaghala le 7ad {date} (fadel {days} yom)");
    }

    private static string NoCredits(Lang lang) => L(lang,
        "You have no credits remaining right now.",
        "لا يوجد رصيد متبقٍ لديك حالياً.",
        "مفيش رصيد فاضل عندك دلوقتي.",
        "Mafeesh raseed fadel 3andak delwa2ty.");

    /// <summary>
    /// What is left, per area, from the one wallet. An unlimited bucket says Unlimited and is never
    /// printed as 0; Reading and Listening are counted with the Shared credits that also fund a paper;
    /// null when nothing at all is left. One Writing letter or Speaking card is two credits from any
    /// pool, which is why the figures are activities and not the raw credit total.
    /// </summary>
    private static string? BalanceBlock(Lang lang, BillingCreditSnapshot s)
    {
        var lines = new List<string>();

        void Add(string label, bool unlimited, int remaining)
        {
            if (unlimited)
            {
                lines.Add($"- {label}: " + L(lang, "Unlimited", "غير محدود", "من غير حدود"));
            }
            else if (remaining > 0)
            {
                lines.Add($"- {label}: {remaining}");
            }
        }

        var shared = Math.Max(0, s.SharedCredits);
        Add(L(lang, "Writing letters", "خطابات Writing"), s.WritingUnlimited, s.AvailableWritingActivities);
        Add(L(lang, "Speaking cards", "بطاقات Speaking"), s.SpeakingUnlimited, s.AvailableSpeakingActivities);
        Add(L(lang, "Reading papers", "اختبارات Reading"), s.ReadingUnlimited, Math.Max(0, s.ReadingTestsRemaining ?? 0) + shared);
        Add(L(lang, "Listening papers", "اختبارات Listening"), s.ListeningUnlimited, Math.Max(0, s.ListeningTestsRemaining ?? 0) + shared);

        // Shared and Flexible credits fund every one of the four, so the figures above overlap.
        var overlap = lines.Count > 1 && (shared > 0 || s.FlexibleCredits > 0)
            ? L(lang,
                "Shared and Flexible credits can each be spent only once, so these figures overlap: using credits on one reduces the others.",
                "يمكن إنفاق الرصيد المشترك والمرن مرة واحدة فقط، لذا تتداخل هذه الأرقام: استخدام الرصيد في أحدها يقلّل الباقي.",
                "الرصيد المشترك والمرن بيتصرف مرة واحدة بس، عشان كده الأرقام دي متداخلة: لما تستخدم الرصيد في واحد بيقلّ الباقي.")
            : null;

        Add(L(lang, "Full mock attempts", "محاولات الموك الكاملة"), false, s.MockExamsRemaining);

        if (lines.Count == 0) return null;

        return Join(
            L(lang, "Credits remaining:", "الرصيد المتبقي:", "الرصيد اللي فاضل:", "El raseed elly fadel:"),
            string.Join("\n", lines),
            overlap);
    }

    /// <summary>
    /// The action line: a markdown link on its own line. Open for a place, Start
    /// for a timed activity. The label is the registry's title, never model text. The button
    /// verbs are the same in Modern Standard and Egyptian Arabic, and stay English for Franco,
    /// so L falls back to them without extra arguments.
    /// </summary>
    private static string ActionLink(Lang lang, CompanionDestinationResolution r)
    {
        // A title that already starts with an action ("Start a Writing task") is the label as it is: a verb in
        // front of it made "Start Start a writing task" and "Open Start a writing task".
        if (r.Title.StartsWith("Start ", StringComparison.OrdinalIgnoreCase)
            || r.Title.StartsWith("Open ", StringComparison.OrdinalIgnoreCase)
            || r.Title.StartsWith("ابدأ", StringComparison.Ordinal)
            || r.Title.StartsWith("افتح", StringComparison.Ordinal))
        {
            return $"[{r.Title}]({r.Url})";
        }

        var verb = r.RequiresConfirmation
            ? L(lang, "Start", "ابدأ")
            : L(lang, "Open", "افتح");
        return $"[{verb} {r.Title}]({r.Url})";
    }
}

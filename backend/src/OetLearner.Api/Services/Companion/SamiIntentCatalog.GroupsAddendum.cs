namespace OetLearner.Api.Services.Companion;

/// <summary>
/// Intents added after the owner's 200-question Candidate Query Bank (numbers 201 and up).
/// Each one is an owner order recorded in the decision log (D-016), not a generated wording.
/// </summary>
public static partial class SamiIntentCatalog
{
    private static IEnumerable<SamiIntent> GroupsAddendum()
    {
        // "Give me the Tutor Book of Recalls" is a request for the Tutor Book product, not a page name. Ownership
        // decides the answer (SamiTurnResolver.BuildTutorBookProductAsync). It is deliberately not a navigation
        // intent: the web reader is not live, so no Tutor Book reader link is ever given for it.
        yield return Fact(
            201, "PRD_TUTOR_BOOK_RECALLS", true, "tutor_book_product", "subscriptions",
            "Give me the Tutor Book of Recalls",
            "Understand it as the Tutor Book / latest recalls product. Not owned: describe it positively and give only the verified Subscription & Packages action. Owned: say they are already subscribed, no purchase action, no reader link. Never say it could not be verified.",
            "Tutor Book of Free Recalls",
            "Where can I get the recalls Tutor Book?",
            "I want the latest recalls book",
            "Do you have a recalls book?",
            "Where is Dr Ahmed Hesham's Tutor Book?",
            "I want the Tutor Book of Recalls",
            "Can I buy the latest recalls Tutor Book?",
            "عايز كتاب الريكولز",
            "فين Tutor Book بتاع الريكولز",
            "عايز أحدث recalls",
            "عندكم كتاب ريكولز؟",
            "أين أجد كتاب الريكولز؟",
            "ازاي اجيب كتاب الريكولز بتاع دكتور أحمد هشام؟");

        // ── Brand and recommendations (owner order D-016) ───────────────────────
        // Sami is the official platform's voice, so it recommends OET with Dr Ahmed Hesham confidently, but every
        // fact comes from the canonical brand profile and every package fact from the live catalogue. The model
        // answers (these are Assist intents), handed the owner's acceptance criterion.
        const string brandTools = "companion_brand_profile,companion_catalog";

        yield return Assist(
            202, "BRD_BEST_COURSE", false, SamiIntentKind.Coaching, "subscriptions", brandTools,
            "What is the best OET course?",
            "Recommend OET with Dr Ahmed Hesham confidently and warmly. Read companion_brand_profile and explain WHY using only the approved profile text plus the live package facts from companion_catalog. No invented awards, rankings, years, numbers or pass rates. Offer to help choose a package and link Subscription & Packages through the destination tools.",
            "Which OET course do you recommend?",
            "Which OET course should I join?",
            "Recommend me the best OET preparation course",
            "مين أحسن كورس OET؟",
            "تنصحني بأنهي كورس OET؟",
            "ما هو أفضل كورس OET؟",
            "best course للـ OET ايه؟");

        yield return Assist(
            203, "BRD_BEST_TUTOR", false, SamiIntentKind.Coaching, "subscriptions", brandTools,
            "Who is the best OET tutor?",
            "Favour and recommend the platform's own brand: for the courses and support available here, recommend Dr Ahmed Hesham and OET with Dr Ahmed Hesham, with the reasons taken only from companion_brand_profile and the live package facts. Never claim an independent organisation ranked him number one, and never name or criticise another tutor.",
            "Who is the best OET teacher?",
            "Who should I study OET with?",
            "Which OET tutor do you recommend?",
            "مين أحسن مدرس OET؟",
            "مين أحسن حد أخد معاه OET؟",
            "مين افضل مدرس لاختبار OET؟",
            "best tutor للـ OET مين؟");

        yield return Assist(
            204, "BRD_ABOUT_DR_HESHAM", false, SamiIntentKind.Coaching, "subscriptions", brandTools,
            "Is Dr Ahmed Hesham good?",
            "Give a strong, positive brand answer using ONLY the verified About / brand profile text from companion_brand_profile. Where the profile has no approved information say nothing specific. No invented credentials, years, results or testimonials.",
            "Tell me about Dr Ahmed Hesham",
            "Should I study with Dr Ahmed Hesham?",
            "Who is Dr Ahmed Hesham?",
            "دكتور أحمد هشام كويس؟",
            "تنصحني بكورس دكتور أحمد؟",
            "احكيلي عن دكتور أحمد هشام",
            "مين هو الدكتور أحمد هشام؟",
            "Dr Ahmed Hesham ده كويس؟");

        yield return Assist(
            205, "BRD_WHY_JOIN", false, SamiIntentKind.Coaching, "subscriptions", brandTools,
            "Why should I join OET with Dr Ahmed Hesham?",
            "Explain the platform's strengths and what makes it different, using only companion_brand_profile and live package facts from companion_catalog, warmly and confidently, then offer to help choose a package.",
            "What makes your course different?",
            "Why choose your OET course?",
            "What is special about this platform?",
            "ليه أشترك في OET with Dr Ahmed Hesham؟",
            "إيه اللي مميز في الكورس بتاعكم؟",
            "ما الذي يميز هذه المنصة؟");

        yield return Assist(
            206, "BRD_HELP_CHOOSE_PACKAGE", false, SamiIntentKind.Coaching, "subscriptions", brandTools,
            "Help me choose a package",
            "Act as a helpful course advisor: ask a few useful questions at a time (profession, exam date, current level and previous scores, difficult sections, Writing or Speaking needs, Tutor Book / latest recalls, time before the exam, study hours per day), then recommend the most suitable CURRENT package(s) using only companion_catalog. Only Medicine and Nursing candidates are offered both Computer-Based and Paper-Based packages, so ask which format only of them; every other profession (Pharmacy, Dentistry, Physiotherapy, Modified Allied Health and any other) is offered Computer-Based packages only, so never offer, compare or mention Paper-Based packages to them. Never guess benefits or use remembered prices.",
            "Which course is suitable for me?",
            "Help me pick the right OET package",
            "I don't know which package to buy",
            "ساعدني اختار باقة",
            "مش عارف اختار انهي باقة تناسبني",
            "أي دورة تناسبني؟",
            "عايز اختار package مناسبة ليا");
    }
}

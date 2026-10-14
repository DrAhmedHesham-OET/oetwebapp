namespace OetLearner.Api.Services.Companion;

// Bank numbers 001-100: sections A (account, access, navigation), B (resource
// location and deep links), C (Listening) and D (Reading). Question and
// behaviour text is the owner's, verbatim; variants are English, Egyptian and
// Modern Standard Arabic, and Arabic-English mixtures.
public static partial class SamiIntentCatalog
{
    private static IEnumerable<SamiIntent> GroupsAToD()
    {
        // ── A. Account, access and basic navigation ──────────────────────────
        yield return NavAs(
            1, "NAV_SAMI_LOCATION", true, "companion", "sami_location",
            "Where do I find Sami in the web app?",
            "Open or point to the current Sami launcher/location in the authenticated app; never invent a path.",
            "Where is Sami on the website?",
            "How do I open Sami in the web app?",
            "Where can I find the Sami chat on the platform?",
            "Sami location in web app",
            "فين سامي في الموقع؟",
            "أين أجد سامي في الموقع؟",
            "فين Sami في الـ web app؟",
            "ازاي افتح الـ Sami على الموقع؟");

        yield return NavAs(
            2, "NAV_SAMI_MOBILE", true, "companion", "sami_mobile",
            "How do I open Sami on my phone?",
            "Give the current in-app location for Android/iOS and offer the exact action/deep link when supported.",
            "Where is Sami in the mobile app?",
            "How can I use Sami on Android or iPhone?",
            "How do I find Sami on my mobile?",
            "Sami on mobile",
            "ازاي افتح سامي على الموبايل؟",
            "كيف أفتح سامي على الهاتف؟",
            "ازاي افتح Sami من تطبيق الموبايل؟",
            "فين الـ Sami في الـ mobile app؟");

        yield return Fact(
            3, "ACC_SAMI_INCLUDED", true, "sami_access", "companion",
            "I cannot see Sami. Does my package include it?",
            "Check live entitlement first; explain enabled/disabled status and package source without guessing.",
            "Is Sami included in my package?",
            "Sami is missing from my app. Is it included in my package?",
            "Does my subscription include Sami? I cannot find it.",
            "مش شايف سامي. هو داخل في الباقة بتاعتي؟",
            "لا أرى سامي. هل تشمل باقتي سامي؟",
            "مش شايف Sami، هل الـ package بتاعتي بتشمل Sami؟",
            "الـ Sami مش ظاهر عندي، هو موجود في الـ package؟");

        yield return Fact(
            4, "ACC_SAMI_ACCESS_DENIED", true, "sami_access", "companion",
            "Why is Sami saying access denied?",
            "Read live entitlement and manual override state; identify the actual reason and next action.",
            "Sami says I do not have access. Why?",
            "Why does Sami say I am not allowed to use it?",
            "Why am I blocked from Sami?",
            "Sami access denied error",
            "ليه سامي بيقول ان الوصول ممنوع؟",
            "لماذا يقول سامي إن الوصول مرفوض؟",
            "ليه Sami بيقول access denied؟",
            "ليه ظهرلي access denied في الـ Sami؟");

        yield return Nav(
            5, "NAV_LOGIN", true, "sign.in",
            "How do I log in to the web app?",
            "Provide the verified login route or direct Open action; do not invent URLs.",
            "Where is the login page for the web app?",
            "How can I sign in to the website?",
            "web app login",
            "ازاي ادخل على الموقع؟",
            "كيف يمكنني تسجيل الدخول إلى الموقع؟",
            "فين صفحة الـ login بتاعة الـ web app؟",
            "ازاي اعمل login على الـ website؟");

        yield return Nav(
            6, "NAV_REGISTER", true, "register",
            "Where do I register a new account?",
            "Use the current registration destination and direct link/action.",
            "How do I sign up for a new account?",
            "Where can I create an account?",
            "registration page",
            "فين اعمل حساب على الموقع؟",
            "أين يمكنني إنشاء حساب؟",
            "ازاي اعمل sign up على الموقع؟",
            "فين الـ register بتاع الـ web app؟");

        yield return Support(
            7, "SUP_PASSWORD_RESET", false, "password_reset", "password.reset",
            "I forgot my password. What do I do?",
            "Use the current password-reset/support workflow from live platform knowledge.",
            "How do I reset my password?",
            "I lost my password. How can I get a new one?",
            "Where is the forgot password link?",
            "forgot password",
            "نسيت الباسورد، اعمل ايه؟",
            "نسيت كلمة المرور، ماذا أفعل؟",
            "نسيت الـ password، اعمل ايه؟",
            "ازاي اعمل reset password؟");

        yield return Support(
            8, "SUP_OTP_NOT_RECEIVED", true, "otp", null,
            "I am not receiving the OTP. What should I do?",
            "Give verified troubleshooting steps and current support escalation; no made-up OTP policy.",
            "The verification code never arrives. What should I do?",
            "OTP not received",
            "I am not getting my OTP code on email",
            "كود التحقق مش بيوصل، اعمل ايه؟",
            "لم أستلم رمز التحقق، ماذا أفعل؟",
            "الـ OTP مش بيوصل، اعمل ايه؟",
            "كود الـ OTP مش بيجي على الايميل");

        yield return Fact(
            9, "ACC_DEVICE_LIMIT", true, "devices", "devices",
            "How many devices can I use?",
            "Answer only from current live account/platform policy; do not rely on stale memory.",
            "What is the device limit on my account?",
            "How many phones or laptops can I use?",
            "device limit",
            "اقدر استخدم كام جهاز؟",
            "كم عدد الأجهزة المسموح بها؟",
            "كام device اقدر استخدمه؟",
            "عدد الـ devices المسموح بها");

        yield return Support(
            10, "SUP_LOGGED_OUT", false, "logged_out", "devices",
            "Why did the app log me out?",
            "Explain only verified session/device causes where available and offer troubleshooting.",
            "Why was I logged out of the app?",
            "Why did I get signed out automatically?",
            "unexpected logout",
            "ليه التطبيق عمل لي تسجيل خروج لوحده؟",
            "لماذا تم تسجيل الخروج من التطبيق تلقائيا؟",
            "ليه الـ app عمل logout لوحده؟",
            "ليه بيعمل log out من الـ web app؟");

        yield return Nav(
            11, "NAV_ACTIVE_COURSE", false, "dashboard",
            "Where can I see my active course?",
            "Open the learner dashboard/course area and show owned content only.",
            "Show me my active course",
            "Where do I see my current course?",
            "my active courses",
            "فين اشوف الكورس الشغال بتاعي؟",
            "أين أرى الدورة النشطة الخاصة بي؟",
            "فين اشوف الـ active course بتاعي؟",
            "ازاي اشوف الـ active course بتاعي؟");

        yield return Fact(
            12, "ACC_COURSE_EXPIRY", false, "expiry", "subscriptions",
            "Where can I see when my course expires?",
            "Read live entitlement/expiry and point to the exact account/course area.",
            "When does my course expire?",
            "What is my course expiry date?",
            "How long is my course valid?",
            "course expiry",
            "الكورس هيخلص امتى؟",
            "متى تنتهي صلاحية الدورة؟",
            "الـ course بتاعي هيخلص امتى؟",
            "امتى تنتهي صلاحية الـ course؟");

        yield return Fact(
            13, "ACC_PACKAGE_CURRENT", true, "package", "subscriptions",
            "What package do I currently have?",
            "Read live package entitlement and state it accurately.",
            "Which package am I on?",
            "What subscription do I have?",
            "my package",
            "الباقة اللي معايا ايه؟",
            "ما هي الباقة التي اشتركت بها؟",
            "معايا أنهي package؟",
            "ايه الـ package اللي معايا دلوقتي؟");

        yield return Fact(
            14, "ACC_PACKAGE_CONTENT", true, "package_content", "subscriptions",
            "What content is included in my package?",
            "Return owned modules/resources from live entitlement; never expose locked content.",
            "What does my package include?",
            "What modules and resources does my package cover?",
            "package contents",
            "الباقة بتاعتي بتشمل ايه؟",
            "ماذا تشمل باقتي من محتوى؟",
            "الـ package بتاعتي بتشمل ايه من الـ materials؟",
            "ايه الـ content اللي في الـ package بتاعتي؟");

        yield return Nav(
            15, "NAV_OPEN_COURSE", false, "course.details",
            "Can you open my course for me?",
            "Use a direct deep link/action to the exact owned course when supported.",
            "Open my course",
            "Take me to my course page",
            "open course",
            "افتحلي الكورس بتاعي",
            "هل يمكنك فتح الدورة الخاصة بي؟",
            "افتحلي الـ course بتاعي لو سمحت",
            "وديني على الـ course بتاعي");

        yield return Nav(
            16, "NAV_DASHBOARD", false, "dashboard",
            "Take me back to the home dashboard.",
            "Use the verified dashboard route/action.",
            "Go back to my dashboard",
            "Open the homepage",
            "dashboard",
            "رجعني للداشبورد",
            "ارجع إلى الصفحة الرئيسية من فضلك",
            "رجعني على الـ dashboard بتاعي",
            "ارجع للـ dashboard");

        yield return Nav(
            17, "NAV_NOTIFICATIONS", false, "notifications",
            "Where are my notifications?",
            "Open/point to the current notification area from the live UI map.",
            "Where can I see my notifications?",
            "Open my notifications",
            "Where is the notification bell?",
            "notifications",
            "فين الاشعارات بتاعتي؟",
            "أين أجد الإشعارات؟",
            "فين الـ notifications؟",
            "افتحلي الـ notifications بتاعتي");

        yield return Nav(
            18, "NAV_PROFILE", false, "profile.settings",
            "Where can I update my profile?",
            "Open/point to verified profile settings.",
            "Where are my profile settings?",
            "How do I update my account details?",
            "profile settings",
            "فين اعمل تحديث للبروفايل؟",
            "أين يمكنني تحديث الملف الشخصي؟",
            "فين اعمل update لـ profile بتاعي؟",
            "فين الـ profile settings؟");

        yield return NavAs(
            19, "NAV_CHANGE_PROFESSION", false, "goals", "change_profession",
            "Where can I change my profession?",
            "Use the current profile/goal workflow and explain impact if profession is locked by course entitlement.",
            "How do I change my profession?",
            "Can I update my profession in my profile?",
            "change profession",
            "فين اقدر اغير تخصصي؟",
            "أين يمكنني تحديث مهنتي؟",
            "فين اغير الـ profession بتاعي؟",
            "ينفع اغير الـ profession من الـ profile؟");

        yield return Assist(
            20, "PLN_CHANGE_EXAM_DATE", true, SamiIntentKind.Planning, "goals",
            "companion_preview_study_plan,companion_create_study_plan",
            "Where can I change my exam date?",
            "Open/update the candidate goal if supported; trigger replanning after confirmation.",
            "How do I update my exam date?",
            "Where do I set a new exam date?",
            "change exam date",
            "فين اغير ميعاد الامتحان؟",
            "أين يمكنني تغيير موعد الامتحان؟",
            "فين اغير الـ exam date بتاعي؟",
            "ينفع اعمل update لـ exam date؟");

        yield return Assist(
            21, "PLN_CHANGE_TARGET_SCORE", false, SamiIntentKind.Planning, "goals.targets",
            "",
            "Where can I change my target score?",
            "Open/update candidate goal and preserve history.",
            "How do I update my target score?",
            "Where do I set my target grade?",
            "change target score",
            "فين اغير السكور المستهدف؟",
            "أين يمكنني تغيير الدرجة المستهدفة؟",
            "فين اغير الـ target score؟",
            "ينفع احدث الـ target score بتاعي؟");

        yield return Nav(
            22, "NAV_SUPPORT", true, "support",
            "How do I contact support?",
            "Offer the verified support channel/action; do not fabricate contact details.",
            "Where can I contact the support team?",
            "I need help from support",
            "contact support",
            "ازاي اكلم الدعم؟",
            "كيف أتواصل مع الدعم الفني؟",
            "ازاي اتواصل مع الـ support؟",
            "فين لينك الـ support بتاع الموقع؟");

        yield return Assist(
            23, "PLN_CONTINUE_LAST_ACTIVITY", true, SamiIntentKind.Planning, null,
            "companion_continue_last_activity",
            "Can you continue from where I stopped last time?",
            "Use saved journey/activity state and open the next relevant task.",
            "Resume where I left off",
            "Continue my last activity",
            "continue from where I stopped",
            "كملني من آخر مكان وقفت عنده",
            "أكمل من آخر نشاط توقفت عنده",
            "كملني من آخر activity كنت فيها",
            "Resume من آخر مكان وقفت عنده");

        yield return Assist(
            24, "PRG_LAST_STUDIED", true, SamiIntentKind.Progress, null,
            "companion_continue_last_activity,get_user_recent_attempts",
            "What was the last thing I studied?",
            "Use actual activity history; say if data is unavailable rather than inventing it.",
            "What did I study most recently?",
            "Which topic did I study last?",
            "last studied",
            "ايه آخر مذاكرة عملتها؟",
            "ما هي آخر دراسة قمت بها؟",
            "ايه آخر topic ذاكرته؟",
            "ايه هو الـ last thing اللي ذاكرته؟");

        yield return Assist(
            25, "PLN_FIRST_TODAY", true, SamiIntentKind.Planning, "next.actions",
            "companion_next_best_action,companion_continue_last_activity,companion_find_destination",
            "What should I open first today?",
            "Use plan + weaknesses + entitlement to choose one next-best action and open it when possible.",
            "What should I start with today?",
            "What is the first thing I should do today?",
            "what to open first today",
            "افتح ايه الاول النهارده؟",
            "ماذا أفتح أولا اليوم؟",
            "أفتح ايه كأول task النهارده؟",
            "ايه أول حاجة أعملها today؟");

        // ── B. Resource location, materials and deep links ───────────────────
        yield return Nav(
            26, "NAV_LISTENING_RECALLS", true, "listening.recalls",
            "Where are the Listening Recalls?",
            "P0 regression test: resolve the exact current Listening Recalls resource from the live resource registry and open it directly. Never answer from model memory.",
            "Where can I find the Listening Recalls?",
            "Where are my recalls?",
            "listening recalls",
            "Where is the Listening Recalls section?",
            "فين ريكولز الليسننج؟",
            "أين أجد ريكولز الاستماع؟",
            "فين الـ Listening Recalls؟",
            "فين الـ recalls بتاعة الـ Listening؟",
            "فين listening recalls",
            "الـrecalls بتاعة listening فين",
            "I need the recall listening tests",
            "Where can I practise the recall listening material?",
            // Modern Standard Arabic and Egyptian phrasings built on "recall exercises", which the
            // semantic stage otherwise pulls toward the Listening videos ("exercises") intent.
            "أين أجد تمارين الريكولز الخاصة بمهارة الاستماع؟",
            "أريد أن أتدرب على ريكولز الاستماع، أين هي؟",
            "فين تمارين الريكولز بتاعة الاستماع؟",
            "فين أسئلة الريكولز بتاعة الليسننج؟");

        yield return Nav(
            27, "NAV_LISTENING_RECALLS_OPEN", true, "listening.recalls",
            "Open my Listening Recalls.",
            "Directly deep-link to the candidate-entitled Listening Recalls destination.",
            "Open my recalls",
            "Take me to the Listening Recalls",
            "Go to my Listening Recalls",
            "افتحلي ريكولز الليسننج",
            "افتح ريكولز الاستماع",
            "افتحلي الـ Listening Recalls",
            "وديني على الـ recalls بتاعة الـ Listening",
            "وديني على listening recalls");

        yield return Nav(
            28, "NAV_READING_RECALLS", true, "reading.recalls",
            "Where are the Reading Recalls?",
            "Resolve and deep-link to the current Reading Recalls destination if entitled.",
            "Where can I find the Reading Recalls?",
            "Open the Reading Recalls section",
            "reading recalls",
            "فين ريكولز الريدنج؟",
            "أين أجد ريكولز القراءة؟",
            "فين الـ Reading Recalls؟",
            "افتحلي الـ recalls بتاعة الـ Reading");

        yield return Nav(
            29, "NAV_WRITING_RECALLS", true, "writing.recalls",
            "Where are the Writing Recalls?",
            "Resolve and deep-link to the current Writing Recalls destination if entitled; do not reproduce protected content in chat.",
            "Where can I find the Writing Recalls?",
            "Open the Writing Recalls section",
            "writing recalls",
            "فين ريكولز الرايتنج؟",
            "أين أجد ريكولز الكتابة؟",
            "فين الـ Writing Recalls؟",
            "افتحلي الـ recalls بتاعة الـ Writing");

        yield return Nav(
            30, "NAV_SPEAKING_RECALLS", true, "speaking.recalls",
            "Where are the Speaking Recalls?",
            "Resolve and deep-link to the current Speaking Recalls destination if entitled; no live role-play in Sami.",
            "Where can I find the Speaking Recalls?",
            "Open the Speaking Recalls section",
            "speaking recalls",
            "فين ريكولز السبيكنج؟",
            "أين أجد ريكولز التحدث؟",
            "فين الـ Speaking Recalls؟",
            "افتحلي الـ recalls بتاعة الـ Speaking");

        yield return Nav(
            31, "NAV_TUTOR_BOOK", true, "tutor.book",
            "Where is the Tutor Book?",
            "Open the exact owned Tutor Book resource/location; respect entitlement.",
            "Where can I find the Tutor Book?",
            "Open the Tutor Book",
            "Where do I get the Tutor's Book?",
            "tutor book",
            "فين كتاب التيوتر بتاعي؟",
            "أين أجد كتاب التيوتر؟",
            "فين الـ Tutor Book؟",
            "افتحلي الـ Tutor Book بتاعي");

        yield return Nav(
            32, "NAV_READING_DICTIONARY", true, "reading.dictionary",
            "Where is the Reading dictionary?",
            "Open the exact reading dictionary/common-word resource if included in the package.",
            "Where can I find the reading dictionary?",
            "Open the Reading dictionary",
            "reading dictionary",
            "فين ديكشنري الريدنج؟",
            "أين أجد قاموس القراءة؟",
            "فين الـ Reading dictionary؟",
            "افتحلي الـ dictionary بتاع الـ Reading");

        yield return Nav(
            33, "NAV_TUTOR_BOOK_AUDIO", true, "tutor.book.audio",
            "Where are the Listening audios for the Tutor Book?",
            "Use current resource metadata/deep link; do not guess a Telegram/web-app location.",
            "Where can I find the Tutor Book audio files?",
            "Where do I listen to the Tutor Book audio?",
            "Tutor Book listening audios",
            "فين الاوديوهات بتاعة كتاب التيوتر؟",
            "أين أجد صوتيات كتاب التيوتر؟",
            "فين الـ audios بتاعة الـ Tutor Book؟",
            "فين الـ Listening audios بتاعة الـ Tutor Book؟");

        yield return Nav(
            34, "NAV_TUTOR_BOOK_ANSWERS", true, "tutor.book.answers",
            "Where are the Tutor Book answers?",
            "Use the verified current destination; do not invent a location.",
            "Where can I find the answers for the Tutor Book?",
            "Tutor Book answer key",
            "Where is the Tutor Book solutions section?",
            "tutor book answers",
            "فين اجابات كتاب التيوتر؟",
            "أين أجد حلول كتاب التيوتر؟",
            "فين الـ answers بتاعة الـ Tutor Book؟",
            "عايز الـ answer key بتاع الـ Tutor Book");

        yield return Nav(
            35, "NAV_COURSE_MATERIALS", true, "materials",
            "Where are my course materials?",
            "Open the correct materials hub/module for the owned course.",
            "Where can I find my course resources?",
            "Where is the materials section of my course?",
            "course materials",
            "فين ماتيريال الكورس بتاعي؟",
            "أين أجد مواد الدورة؟",
            "فين الـ materials بتاعة الـ course؟",
            "فين ملفات الـ course بتاعي؟");

        yield return Nav(
            36, "NAV_VIDEOS", false, "videos",
            "Where are my videos?",
            "Open the current video/course area filtered to the candidate-owned package/profession.",
            "Where can I find my course videos?",
            "Open my videos",
            "Where are the video lessons?",
            "videos",
            "فين الفيديوهات بتاعتي؟",
            "أين أجد مقاطع الفيديو الخاصة بي؟",
            "فين الـ videos بتاعتي؟",
            "افتحلي الـ video lessons");

        yield return NavAs(
            37, "NAV_VIDEOS_WRITING", false, "videos", "videos_writing",
            "Where are the Writing videos?",
            "Open owned Writing video area only; do not expose Crash-only/other-package video titles.",
            "Where can I find the Writing videos?",
            "Open the Writing video lessons",
            "writing videos",
            "فين فيديوهات الرايتنج؟",
            "أين أجد فيديوهات الكتابة؟",
            "فين الـ Writing videos؟",
            "افتحلي الـ videos بتاعة الـ Writing");

        yield return NavAs(
            38, "NAV_VIDEOS_SPEAKING", false, "videos", "videos_speaking",
            "Where are the Speaking videos?",
            "Open owned Speaking video area only.",
            "Where can I find the Speaking videos?",
            "Open the Speaking video lessons",
            "speaking videos",
            "فين فيديوهات السبيكنج؟",
            "أين أجد فيديوهات التحدث؟",
            "فين الـ Speaking videos؟",
            "افتحلي الـ videos بتاعة الـ Speaking");

        yield return NavAs(
            39, "NAV_VIDEOS_LISTENING", false, "videos", "videos_listening",
            "Where are the Listening videos?",
            "Open owned Listening video area only.",
            "Where can I find the Listening videos?",
            "Open the Listening video lessons",
            "listening videos",
            "فين فيديوهات الليسننج؟",
            "أين أجد فيديوهات الاستماع؟",
            "فين الـ Listening videos؟",
            "افتحلي الـ videos بتاعة الـ Listening");

        yield return NavAs(
            40, "NAV_VIDEOS_READING", false, "videos", "videos_reading",
            "Where are the Reading videos?",
            "Open owned Reading video area only.",
            "Where can I find the Reading videos?",
            "Open the Reading video lessons",
            "reading videos",
            "فين فيديوهات الريدنج؟",
            "أين أجد فيديوهات القراءة؟",
            "فين الـ Reading videos؟",
            "افتحلي الـ videos بتاعة الـ Reading");

        yield return Nav(
            41, "NAV_BASIC_ENGLISH", false, "basic.english",
            "Where can I find the Basic English course?",
            "Open only if entitled; otherwise explain access path without leaking content.",
            "Open the Basic English course",
            "Where do I find Basic English?",
            "basic english",
            "فين كورس بيسك انجلش؟",
            "أين أجد دورة الإنجليزية الأساسية؟",
            "فين كورس الـ Basic English؟",
            "فين الـ Basic English course بتاعي؟");

        yield return Nav(
            42, "NAV_GRAMMAR_MATERIAL", false, "grammar.practice",
            "Where is the grammar material?",
            "Route to the current grammar/basic English resource available to the user.",
            "Where can I find the grammar resources?",
            "Where do I practise grammar?",
            "grammar materials",
            "فين ماتيريال الجرامر؟",
            "أين أجد مواد القواعد؟",
            "فين الـ grammar material؟",
            "فين مصادر الـ grammar؟");

        yield return Nav(
            43, "NAV_VOCABULARY_MATERIAL", false, "vocabulary",
            "Where is the vocabulary material?",
            "Route to current vocabulary/dictionary resource available to the user.",
            "Where can I find the vocabulary resources?",
            "Where is the vocab material?",
            "vocabulary",
            "فين ماتيريال الفوكاب؟",
            "أين أجد مواد المفردات؟",
            "فين الـ vocabulary material؟",
            "فين ملفات الـ vocab؟");

        yield return Nav(
            44, "NAV_PRACTICE_EXAMS", false, "practice.hub",
            "Where do I find practice exams?",
            "Open the correct Practice area for the owned package.",
            "Where can I find practice tests?",
            "Where are the practice papers?",
            "practice exams",
            "فين امتحانات التدريب؟",
            "أين أجد الامتحانات التدريبية؟",
            "فين الـ practice exams؟",
            "فين الـ practice tests؟");

        yield return Nav(
            45, "NAV_FULL_MOCKS", false, "mock.exams",
            "Where do I find the full mocks?",
            "Open current mock area; respect package/credit restrictions.",
            "Where are the full mock exams?",
            "Where can I take a full mock test?",
            "mock exams",
            "فين الموكات الكاملة؟",
            "أين أجد امتحانات المحاكاة الكاملة؟",
            "فين الـ full mock exams؟",
            "فين الـ mocks الكاملة؟");

        yield return Nav(
            46, "NAV_LISTENING_MOCK_START", false, "mock.start.listening",
            "Where do I start a Listening mock?",
            "Open the exact Listening practice/mock start action.",
            "How do I start a Listening mock test?",
            "Where can I begin a Listening mock exam?",
            "start listening mock",
            "ازاي ابدأ موك ليسننج؟",
            "كيف أبدأ موك الاستماع؟",
            "فين ابدأ الـ Listening mock؟",
            "ازاي ابدأ Listening mock test؟");

        yield return Nav(
            47, "NAV_READING_MOCK_START", false, "mock.start.reading",
            "Where do I start a Reading mock?",
            "Open the exact Reading practice/mock start action.",
            "How do I start a Reading mock test?",
            "Where can I begin a Reading mock exam?",
            "start reading mock",
            "ازاي ابدأ موك ريدنج؟",
            "كيف أبدأ موك القراءة؟",
            "فين ابدأ الـ Reading mock؟",
            "ازاي ابدأ Reading mock test؟");

        yield return Nav(
            48, "NAV_WRITING_SUBMIT", false, "writing.start",
            "Where do I submit a Writing letter?",
            "Open the dedicated Writing Assessment workflow if the user has access/credits.",
            "How do I upload my Writing letter?",
            "Where can I start a Writing task?",
            "submit Writing letter",
            "فين ابعت ليتر الرايتنج؟",
            "أين أرسل رسالة الكتابة؟",
            "فين اعمل submit لـ Writing letter؟",
            "فين ارفع الـ letter بتاعتي في الـ Writing؟");

        yield return Nav(
            49, "NAV_SPEAKING_START", false, "speaking.start",
            "Where do I start a Speaking assessment?",
            "Open the dedicated Speaking Assessment/practice workflow if entitled; Sami itself must not simulate the patient.",
            "How do I begin a Speaking assessment?",
            "Where can I start Speaking practice?",
            "start speaking assessment",
            "فين ابدأ اسسمنت السبيكنج؟",
            "أين أبدأ تقييم التحدث؟",
            "فين ابدأ الـ Speaking assessment؟",
            "ازاي ابدأ Speaking practice؟");

        yield return Nav(
            50, "NAV_WRITING_HISTORY", false, "writing.submissions",
            "Where are my previous Writing submissions?",
            "Open Writing post-submissions/history area if implemented.",
            "Where can I see my past Writing submissions?",
            "Where is my Writing history?",
            "previous writing submissions",
            "فين السجل السابق بتاع الرايتنج؟",
            "أين أجد سجل الكتابة السابق؟",
            "فين الـ previous submissions بتاعة الـ Writing؟",
            "فين الـ history بتاع الـ Writing؟");

        yield return Nav(
            51, "NAV_SPEAKING_HISTORY", false, "speaking.submissions",
            "Where are my previous Speaking submissions?",
            "Open Speaking post-submissions/history area if implemented.",
            "Where can I see my past Speaking submissions?",
            "Where is my Speaking history?",
            "previous speaking submissions",
            "فين السجل السابق بتاع السبيكنج؟",
            "أين أجد سجل التحدث السابق؟",
            "فين الـ previous submissions بتاعة الـ Speaking؟",
            "فين الـ history بتاع الـ Speaking؟");

        yield return Nav(
            52, "NAV_LISTENING_RESULTS", false, "submissions.history",
            "Where can I see my Listening results?",
            "Open the relevant results/history view.",
            "Where are my Listening scores?",
            "Where do I check the results of my Listening tests?",
            "listening results",
            "فين نتايج الليسننج بتاعتي؟",
            "أين أرى نتائج الاستماع؟",
            "فين الـ results بتاعة الـ Listening؟",
            "فين اشوف سكور الـ Listening؟");

        yield return Nav(
            53, "NAV_READING_RESULTS", false, "submissions.history",
            "Where can I see my Reading results?",
            "Open the relevant results/history view.",
            "Where are my Reading scores?",
            "Where do I check the results of my Reading tests?",
            "reading results",
            "فين نتايج الريدنج بتاعتي؟",
            "أين أرى نتائج القراءة؟",
            "فين الـ results بتاعة الـ Reading؟",
            "فين اشوف سكور الـ Reading؟");

        yield return Nav(
            54, "NAV_WRITING_RESULT", false, "writing.submissions",
            "Where can I see my Writing result?",
            "Open dedicated Writing result/report for the selected submission.",
            "Where is my Writing feedback report?",
            "Where do I check my Writing score?",
            "writing result",
            "فين نتيجة الرايتنج بتاعتي؟",
            "أين أرى نتيجة الكتابة؟",
            "فين الـ result بتاع الـ Writing؟",
            "فين اشوف تقرير الـ Writing؟");

        yield return Nav(
            55, "NAV_SPEAKING_RESULT", false, "speaking.submissions",
            "Where can I see my Speaking result?",
            "Open dedicated Speaking result/report for the selected session.",
            "Where is my Speaking feedback report?",
            "Where do I check my Speaking score?",
            "speaking result",
            "فين نتيجة السبيكنج بتاعتي؟",
            "أين أرى نتيجة التحدث؟",
            "فين الـ result بتاع الـ Speaking؟",
            "فين اشوف تقرير الـ Speaking؟");

        yield return Nav(
            56, "NAV_WEEKLY_LIVE_SESSIONS", false, "live.classes",
            "Where are the weekly live sessions?",
            "Use current schedule/resource metadata; do not hallucinate dates or locations.",
            "Where can I find the weekly live classes?",
            "Where do I join the weekly live sessions?",
            "weekly live sessions",
            "فين حصص اللايف الاسبوعية؟",
            "أين أجد جلسات مباشرة أسبوعية؟",
            "فين الـ weekly live sessions؟",
            "فين الـ live classes الأسبوعية؟");

        yield return NavAs(
            57, "NAV_PREVIOUS_WORKSHOP", false, "videos", "previous_workshop",
            "Where can I watch a previous workshop?",
            "If the resource exists and the candidate is entitled, open it; do not summarise protected workshop content in Sami.",
            "Where are the recorded workshops?",
            "How do I watch an old workshop?",
            "previous workshop recordings",
            "فين اشوف الورشة السابقة؟",
            "أين يمكنني مشاهدة ورشة سابقة؟",
            "فين اشوف الـ workshop السابقة؟",
            "فين تسجيل الـ previous workshop؟");

        yield return Nav(
            58, "NAV_PACKAGE_DETAILS", false, "course.details",
            "Where is the course description or package details?",
            "Open current package/course details from live configuration.",
            "Where can I see my package details?",
            "Where is the course details page?",
            "course description",
            "فين تفاصيل الباقة والكورس؟",
            "أين أجد وصف الدورة وتفاصيل الباقة؟",
            "فين الـ package details بتاعت الـ course؟",
            "فين الـ course description؟");

        yield return Trust(
            59, "TRU_EXACT_LINK", true, "exact_link", null,
            "Can you send me the exact link to this resource?",
            "Return a verified live deep link only; never synthesize a URL.",
            "Give me the direct link to this page",
            "I need the exact URL for this resource",
            "exact link please",
            "ممكن تبعتلي اللينك بتاع الصفحة دي بالظبط؟",
            "ارسل لي الرابط الدقيق لهذا المصدر",
            "ممكن تديني الـ direct link بتاع الـ resource ده؟",
            "ابعتلي الـ exact link للصفحة دي");

        yield return Assist(
            60, "PLN_NEXT_CLICK", false, SamiIntentKind.Planning, null,
            "companion_find_destination,companion_next_best_action",
            "I am on this page-where should I click next?",
            "Use current-page context to point to or execute the exact next action without requiring copy-paste.",
            "What should I click next on this page?",
            "Where do I go next from this page?",
            "what is next on this page",
            "انا في الصفحة دي، اضغط على ايه بعد كده؟",
            "أنا في هذه الصفحة، على ماذا أضغط بعد ذلك؟",
            "انا في الـ page دي، اضغط على ايه بعد كده؟",
            "أروح فين بعد كده من الـ page دي؟");

        // ── C. Listening study and coaching ──────────────────────────────────
        yield return Assist(
            61, "CCH_LISTENING_TODAY", false, SamiIntentKind.Coaching, "listening.practice",
            "companion_next_best_action,companion_continue_last_activity,companion_learning_fingerprint",
            "How should I study Listening today?",
            "Use latest Listening score, weak part, available time and exam date; recommend one concrete task.",
            "What should I do for Listening today?",
            "What Listening practice should I do today?",
            "listening study plan for today",
            "اذاكر ايه في الليسننج النهارده؟",
            "ماذا أدرس في الاستماع اليوم؟",
            "اذاكر ايه في الـ Listening النهارده؟",
            "عايز اتدرب على الـ Listening النهارده");

        yield return Assist(
            62, "CCH_LISTENING_PARTA_SPELLING", false, SamiIntentKind.Coaching, "listening.dictation",
            "companion_train_mistakes",
            "My Listening Part A spelling is weak. What should I do?",
            "Use personal error history when available; suggest targeted dictation/spelling practice.",
            "My spelling in Listening Part A is poor. How do I improve it?",
            "How can I get better at spelling in Part A of Listening?",
            "Listening Part A spelling weakness",
            "التهجئة بتاعتي ضعيفة في بارت ايه بتاع الليسننج. اعمل ايه؟",
            "التهجئة ضعيفة لدي في بارت A من الاستماع، ماذا أفعل؟",
            "الـ spelling بتاعي ضعيف في Listening Part A، اعمل ايه؟",
            "ازاي احسن الـ spelling في Part A بتاع الـ Listening؟");

        yield return Assist(
            63, "CCH_LISTENING_DRUG_NAMES", false, SamiIntentKind.Coaching, "listening.dictation",
            "companion_train_mistakes,search_recall_set",
            "I keep missing drug names in Listening Part A. How can I improve?",
            "Build personalised medical-term spelling practice from actual missed words where available.",
            "How can I stop getting drug names wrong in Listening Part A?",
            "I get the drug names wrong in Part A of the Listening test. How can I get better?",
            "Listening Part A drug names",
            "بفوّت اسماء الادوية في ليسننج بارت ايه، ازاي احسن؟",
            "أخطئ في أسماء الأدوية في بارت A من الاستماع، كيف أتحسن؟",
            "بفوّت الـ drug names في Listening Part A، ازاي احسن؟",
            "بغلط في اسماء الـ drugs في الـ Listening Part A");

        yield return Assist(
            64, "CCH_LISTENING_NUMBERS_DATES", false, SamiIntentKind.Coaching, "listening.dictation",
            "",
            "I keep missing numbers and dates in Part A. Train me.",
            "Offer targeted numbers/dates dictation or point to the correct practice resource.",
            "Train me on numbers and dates in Listening Part A",
            "How do I stop mishearing numbers and dates in Part A?",
            "numbers and dates dictation",
            "بفوّت الارقام والتواريخ في بارت ايه، دربني",
            "أخطئ في الأرقام والتواريخ في بارت A، درّبني",
            "بفوّت الـ numbers و dates في Part A، دربني",
            "عايز تدريب على numbers و dates في Listening Part A");

        yield return Assist(
            65, "CCH_LISTENING_PART_B", false, SamiIntentKind.Coaching, null,
            "get_user_recent_attempts,companion_learning_fingerprint",
            "How can I improve Listening Part B?",
            "Diagnose paraphrase/distractor issues from actual performance when available.",
            "What should I do to get better at Listening Part B?",
            "Tips for Listening Part B",
            "Why do I struggle with Part B in Listening?",
            "improve listening part b",
            "ازاي احسن بارت بي في الليسننج؟",
            "كيف أتحسن في بارت B من الاستماع؟",
            "ازاي احسن الـ Listening Part B؟",
            "عايز اتحسن في Part B بتاع الـ Listening");

        yield return Assist(
            66, "CCH_LISTENING_PART_C", false, SamiIntentKind.Coaching, null,
            "get_user_recent_attempts,companion_learning_fingerprint",
            "How can I improve Listening Part C?",
            "Prioritise inference, stance, paraphrase and distractor reasoning based on history.",
            "What should I do to get better at Listening Part C?",
            "Tips for Listening Part C",
            "Why do I struggle with Part C in Listening?",
            "improve listening part c",
            "ازاي احسن بارت سي في الليسننج؟",
            "كيف أتحسن في بارت C من الاستماع؟",
            "ازاي احسن الـ Listening Part C؟",
            "عايز اتحسن في Part C بتاع الـ Listening");

        yield return Assist(
            67, "PRG_LISTENING_SCORE_DROP", false, SamiIntentKind.Progress, null,
            "companion_why_score_change,get_user_recent_attempts",
            "Why did my Listening score drop?",
            "Use evidence from recent attempts; separate evidence from hypotheses.",
            "Why is my Listening score lower than before?",
            "My Listening score went down. Why?",
            "listening score drop",
            "ليه سكور الليسننج بتاعي نزل؟",
            "لماذا انخفضت الدرجة في الاستماع؟",
            "ليه الـ Listening score بتاعي نزل؟",
            "ليه الـ score في الـ Listening قل؟");

        yield return Assist(
            68, "PLN_LISTENING_NEXT_TEST", false, SamiIntentKind.Planning, "listening.practice",
            "companion_next_best_action",
            "Which Listening test should I do next?",
            "Choose from owned/available practice based on weakness and plan.",
            "What Listening test should I take next?",
            "Which Listening paper should I do next?",
            "next listening test",
            "اعمل انهي اختبار ليسننج بعد كده؟",
            "أي اختبار استماع يجب أن أجريه بعد ذلك؟",
            "اعمل انهي Listening test بعد كده؟",
            "ايه الـ Listening test التالي؟");

        yield return Assist(
            69, "PLN_LISTENING_20_MIN", false, SamiIntentKind.Planning, "listening.practice",
            "companion_next_best_action",
            "I only have 20 minutes for Listening. What should I do?",
            "Give a time-boxed single best action.",
            "I have 20 minutes for Listening. What is the best thing to do?",
            "What can I do for Listening in 20 minutes?",
            "20 minutes Listening practice",
            "معايا 20 دقيقة بس في الليسننج، اعمل ايه؟",
            "لدي 20 دقيقة فقط للاستماع، ماذا أفعل؟",
            "معايا 20 minutes بس في الـ Listening، اعمل ايه؟",
            "عندي 20 دقيقة Listening بس، أذاكر ايه؟");

        yield return Assist(
            70, "PLN_PART_A_OR_C", false, SamiIntentKind.Planning, null,
            "get_user_recent_attempts,companion_learning_fingerprint",
            "Should I do Part A or Part C today?",
            "Choose from current weakness/score trend, not a generic answer.",
            "Which should I practise today, Part A or Part C?",
            "Part A or Part C for Listening today?",
            "Should I focus on Part A or Part C in Listening today?",
            "اعمل بارت ايه ولا بارت سي النهارده؟",
            "هل أتدرب على بارت A أم بارت C اليوم؟",
            "اعمل Part A ولا Part C النهارده؟",
            "أركز على Part A ولا Part C في الـ Listening النهارده؟");

        yield return Assist(
            71, "CCH_ANALYSE_LISTENING_MISTAKES", false, SamiIntentKind.Coaching, null,
            "get_user_recent_attempts,companion_train_mistakes",
            "Can you analyse these Listening mistakes?",
            "Use uploaded/visible mistakes; identify patterns without inventing unseen errors.",
            "Can you look at my Listening mistakes and find a pattern?",
            "Please review these Listening errors",
            "analyse my listening mistakes",
            "حللي الغلطات بتاعتي في الليسننج",
            "هل يمكنك تحليل أخطائي في الاستماع؟",
            "حللي الـ mistakes بتاعتي في الـ Listening",
            "ممكن تراجع الـ errors بتاعتي في Listening؟");

        yield return Assist(
            72, "MEM_SPELLING_LIST", false, SamiIntentKind.Memory, "listening.dictation",
            "companion_train_mistakes,save_user_note",
            "Can you make me a spelling list from my mistakes?",
            "Create/save a personal list only from actual errors/history.",
            "Can you build a spelling list from the words I got wrong?",
            "Make a spelling list from my errors",
            "my spelling list",
            "اعملي لستة تهجئة من الغلطات بتاعتي",
            "هل يمكنك إعداد قائمة تهجئة من أخطائي؟",
            "اعملي spelling list من الـ mistakes بتاعتي",
            "عايز spelling list من الغلطات بتاعتي في الـ Listening");

        yield return Assist(
            73, "CCH_QUIZ_LISTENING_ERRORS", false, SamiIntentKind.Coaching, null,
            "companion_train_mistakes",
            "Can you quiz me on my Listening errors?",
            "Generate a short adaptive drill from saved errors.",
            "Quiz me on my Listening mistakes",
            "Can you test me on the Listening questions I got wrong?",
            "listening mistakes quiz",
            "اختبرني في غلطاتي في الليسننج",
            "اختبرني في أخطائي في الاستماع",
            "اعملي quiz على الـ mistakes بتاعتي في الـ Listening",
            "ممكن تعمل لي quiz على errors الـ Listening؟");

        yield return Assist(
            74, "CCH_LISTENING_TARGET_SCORE", false, SamiIntentKind.Coaching, null,
            "lookup_rulebook_rule",
            "What Listening score should I aim for in practice?",
            "Use approved Dr Hesham target methodology vs official OET facts and label the distinction.",
            "What score should I aim for in Listening practice?",
            "What is a good Listening score to target?",
            "Listening target score",
            "المفروض اوصل لكام سكور في الليسننج في التدريب؟",
            "ما هي الدرجة التي يجب أن أستهدفها في الاستماع أثناء التدريب؟",
            "المفروض اجيب كام score في الـ Listening practice؟",
            "ايه الـ target score المناسب في الـ Listening؟");

        yield return Assist(
            75, "PRG_LISTENING_TEST_COUNT", false, SamiIntentKind.Progress, null,
            "get_user_recent_attempts",
            "How many Listening tests have I completed?",
            "Read actual completion history.",
            "How many Listening tests have I done so far?",
            "What is the number of Listening tests I have finished?",
            "listening tests completed",
            "خلصت كام اختبار ليسننج؟",
            "كم اختبار استماع أكملت؟",
            "خلصت كام Listening test؟",
            "عملت كام Listening test لحد دلوقتي؟");

        yield return Assist(
            76, "PRG_LISTENING_WEAKEST_PART", false, SamiIntentKind.Progress, null,
            "get_user_recent_attempts,companion_learning_fingerprint",
            "Which Listening part is my weakest?",
            "Calculate from actual history and explain confidence/data coverage.",
            "Which part of Listening am I weakest in?",
            "What is my weakest Listening part?",
            "weakest listening part",
            "انهي بارت في الليسننج انا ضعيف فيه؟",
            "أي جزء في الاستماع هو الأضعف عندي؟",
            "انهي Part في الـ Listening هو الأضعف؟",
            "ايه أضعف part عندي في الـ Listening؟");

        yield return Assist(
            77, "PLN_LISTENING_NEXT_TASK", false, SamiIntentKind.Planning, "listening.practice",
            "companion_continue_last_activity,companion_next_best_action",
            "Open my next Listening task.",
            "Deep-link to the plan-selected owned resource.",
            "Take me to my next Listening task",
            "Open the next Listening practice",
            "next listening task",
            "افتحلي المهمة التالية في الليسننج",
            "افتح المهمة التالية في الاستماع",
            "افتحلي الـ next Listening task",
            "وديني على الـ Listening task الجاية");

        yield return Assist(
            78, "CCH_EXPLAIN_LISTENING_WRONG", false, SamiIntentKind.Coaching, null,
            "get_user_recent_attempts",
            "Explain why I got this Listening question wrong.",
            "Use current question/transcript/context; do not invent audio content.",
            "Why did I get this Listening question wrong?",
            "Can you explain my mistake in this Listening question?",
            "explain this listening answer",
            "اشرحلي ليه غلطت في سؤال الليسننج ده",
            "اشرح لي لماذا أخطأت في سؤال الاستماع هذا",
            "ليه جاوبت غلط في الـ Listening question دي؟",
            "اشرحلي الـ mistake بتاعتي في الـ Listening question");

        yield return Assist(
            79, "CCH_LISTENING_CHANGED_ANSWER", false, SamiIntentKind.Coaching, null,
            "companion_learning_fingerprint",
            "I changed my answer at the end-is that hurting me?",
            "Use actual answer-change data if available; otherwise say data is insufficient and propose tracking.",
            "I change my answer at the end of the Listening test. Is that hurting my score?",
            "Is it bad that I change my Listening answers at the last minute?",
            "changed answers listening",
            "بغير الاجابة في الاخر في الليسننج، ده بيضرني؟",
            "هل تغيير الإجابات في الآخر يضرني في الاستماع؟",
            "بغير الـ answer في الآخر في الـ Listening، ده بيأثر عليا؟",
            "لو غيرت الـ answers في الآخر، هل ده بيضرني في الـ Listening؟");

        yield return Assist(
            80, "MEM_SAVE_LISTENING_ERRORS", false, SamiIntentKind.Memory, null,
            "companion_train_mistakes",
            "Can you remember my recurring Listening mistakes for later?",
            "Save permitted learner-specific error DNA, not global course content.",
            "Please save my repeated Listening mistakes for next time",
            "Remember my common Listening errors",
            "save my listening mistakes",
            "احفظلي الغلطات اللي بتتكرر معايا في الليسننج",
            "احفظ لي أخطائي المتكررة في الاستماع",
            "احفظلي الـ mistakes اللي بتتكرر في الـ Listening",
            "خزن الـ Listening errors بتاعتي عشان بعدين");

        // ── D. Reading study and coaching ────────────────────────────────────
        yield return Assist(
            81, "CCH_READING_TODAY", false, SamiIntentKind.Coaching, "reading.practice",
            "companion_next_best_action,companion_continue_last_activity",
            "How should I study Reading today?",
            "Use score/weakness/time/exam date and choose one high-value Reading action.",
            "What should I do for Reading today?",
            "What Reading practice should I do today?",
            "reading study plan for today",
            "اذاكر ايه في الريدنج النهارده؟",
            "ماذا أدرس في القراءة اليوم؟",
            "اذاكر ايه في الـ Reading النهارده؟",
            "عايز اتدرب على الـ Reading النهارده");

        yield return Assist(
            82, "CCH_READING_PART_A_14", false, SamiIntentKind.Coaching, null,
            "get_user_recent_attempts,companion_learning_fingerprint",
            "My Reading Part A is 14/20. What should I focus on?",
            "Diagnose scanning/timing/locating issues using history and approved method.",
            "I get 14 out of 20 in Reading Part A. What should I improve?",
            "Reading Part A 14/20, where should I focus?",
            "What should I focus on after getting 14/20 in Part A of Reading?",
            "جبت 14 من 20 في ريدنج بارت ايه، اركز على ايه؟",
            "حصلت على 14 من 20 في بارت A من القراءة، على ماذا أركز؟",
            "جبت 14/20 في الـ Reading Part A، أركز على ايه؟",
            "الـ Reading Part A بتاعي 14 من 20، أركز على ايه؟");

        yield return Assist(
            83, "CCH_READING_PART_A_TIMING", false, SamiIntentKind.Coaching, "reading.drills",
            "companion_learning_fingerprint",
            "I keep running out of time in Reading Part A. Help me.",
            "Give targeted timing strategy and practice action.",
            "I run out of time in Reading Part A. What can I do?",
            "How do I finish Reading Part A on time?",
            "Reading Part A time management",
            "الوقت بيخلص عليا في ريدنج بارت ايه، ساعدني",
            "ينفد مني الوقت في بارت A من القراءة، ساعدني",
            "الوقت بيخلص في Reading Part A، ساعدني",
            "مش بلحق اخلص Reading Part A في الوقت");

        yield return Assist(
            84, "CCH_READING_PART_B", false, SamiIntentKind.Coaching, null,
            "get_user_recent_attempts",
            "How can I improve Reading Part B?",
            "Target gist/purpose/context based on actual performance.",
            "What should I do to get better at Reading Part B?",
            "Tips for Reading Part B",
            "Why do I struggle with Part B in Reading?",
            "improve reading part b",
            "ازاي احسن بارت بي في الريدنج؟",
            "كيف أتحسن في بارت B من القراءة؟",
            "ازاي احسن الـ Reading Part B؟",
            "عايز اتحسن في Part B بتاع الـ Reading");

        yield return Assist(
            85, "CCH_READING_PART_C", false, SamiIntentKind.Coaching, null,
            "get_user_recent_attempts",
            "How can I improve Reading Part C?",
            "Target inference, writer attitude, evidence and distractor reasoning.",
            "What should I do to get better at Reading Part C?",
            "Tips for Reading Part C",
            "Why do I struggle with Part C in Reading?",
            "improve reading part c",
            "ازاي احسن بارت سي في الريدنج؟",
            "كيف أتحسن في بارت C من القراءة؟",
            "ازاي احسن الـ Reading Part C؟",
            "عايز اتحسن في Part C بتاع الـ Reading");

        yield return Assist(
            86, "CCH_READING_KEYWORD_TRAP", false, SamiIntentKind.Coaching, null,
            "",
            "I keep choosing options that repeat words from the text. Why?",
            "Explain keyword-trap/distractor reasoning and give one short drill.",
            "Why do I keep picking answers that copy words from the text in Reading?",
            "I always choose the option with the same words as the text. Why is that wrong?",
            "keyword trap in Reading",
            "ليه بختار الاجابة اللي فيها نفس كلمات النص في الريدنج؟",
            "لماذا أختار الخيارات التي تكرر كلمات النص في القراءة؟",
            "ليه بختار الـ option اللي بتكرر words من الـ text في الـ Reading؟",
            "يعني ايه keyword trap في الـ Reading؟");

        yield return Assist(
            87, "PLN_READING_NEXT_TEST", false, SamiIntentKind.Planning, "reading.practice",
            "companion_next_best_action",
            "Which Reading test should I do next?",
            "Select from entitled resources based on plan/weakness.",
            "What Reading test should I take next?",
            "Which Reading paper should I do next?",
            "next reading test",
            "اعمل انهي اختبار ريدنج بعد كده؟",
            "أي اختبار قراءة يجب أن أجريه بعد ذلك؟",
            "اعمل انهي Reading test بعد كده؟",
            "ايه الـ Reading test التالي؟");

        yield return Assist(
            88, "PLN_READING_25_MIN", false, SamiIntentKind.Planning, "reading.practice",
            "companion_next_best_action",
            "I only have 25 minutes for Reading. What should I do?",
            "Time-box one best action.",
            "I have 25 minutes for Reading. What is the best thing to do?",
            "What can I do for Reading in 25 minutes?",
            "25 minutes Reading practice",
            "معايا 25 دقيقة بس في الريدنج، اعمل ايه؟",
            "لدي 25 دقيقة فقط للقراءة، ماذا أفعل؟",
            "معايا 25 minutes بس في الـ Reading، اعمل ايه؟",
            "عندي 25 دقيقة Reading بس، أذاكر ايه؟");

        yield return Assist(
            89, "PRG_READING_IMPROVED", false, SamiIntentKind.Progress, null,
            "companion_why_score_change,companion_weekly_report",
            "Why did my Reading score improve this week?",
            "Use evidence from attempts, timing and error pattern.",
            "What made my Reading score improve this week?",
            "Why is my Reading score higher this week?",
            "reading score improvement this week",
            "ليه سكور الريدنج بتاعي اتحسن الاسبوع ده؟",
            "لماذا حدث تحسن في الدرجة في القراءة هذا الاسبوع؟",
            "ليه الـ Reading score بتاعي اتحسن الاسبوع ده؟",
            "إيه سبب تحسن الـ Reading score هذا الأسبوع؟");

        yield return Assist(
            90, "PRG_READING_WORSE", false, SamiIntentKind.Progress, null,
            "companion_why_score_change",
            "Why did my Reading score get worse?",
            "Use actual trend evidence and avoid invented causes.",
            "Why has my Reading score gone down?",
            "Why is my Reading result worse than before?",
            "reading score getting worse",
            "ليه سكور الريدنج بتاعي بقى وحش؟",
            "لماذا انخفضت الدرجة في القراءة؟",
            "ليه الـ Reading score بتاعي نزل؟",
            "ليه الـ Reading score بقى أسوأ؟");

        yield return Assist(
            91, "CCH_EXPLAIN_READING_QUESTION", false, SamiIntentKind.Coaching, null,
            "lookup_rulebook_rule",
            "Explain this Reading question.",
            "Use current-page question context; no unnecessary copy-paste request.",
            "Can you explain this Reading question to me?",
            "Help me understand this Reading question",
            "explain reading question",
            "اشرحلي سؤال الريدنج ده",
            "اشرح لي سؤال القراءة هذا",
            "اشرحلي الـ Reading question دي",
            "فهمني الـ question ده في الـ Reading");

        yield return Assist(
            92, "CCH_WHY_OPTION_WRONG", false, SamiIntentKind.Coaching, null,
            "",
            "Why is option B wrong?",
            "Explain from visible passage/question evidence only.",
            "Why is B incorrect?",
            "What is wrong with option B?",
            "Why is option B not the answer?",
            "ليه الاختيار B غلط؟",
            "لماذا الخيار B خطأ؟",
            "ليه الـ option B غلط؟",
            "ليه الـ option B مش صح؟");

        yield return Assist(
            93, "CCH_SHOW_READING_EVIDENCE", false, SamiIntentKind.Coaching, null,
            "",
            "Show me the evidence for the correct answer.",
            "Cite/point to the exact visible evidence without exposing locked content outside the current entitled question.",
            "Which sentence in the text proves the correct answer?",
            "Show me where the answer is in the passage",
            "Point to the evidence for this Reading answer",
            "ورني الدليل على الاجابة الصحيحة",
            "اعرض الدليل على الاجابة الصحيحة",
            "ورني الـ evidence بتاع الـ correct answer",
            "فين الـ evidence في الـ text بتاع الـ answer ده؟");

        yield return Assist(
            94, "CCH_SIMILAR_READING_QUESTION", false, SamiIntentKind.Coaching, null,
            "",
            "Can you give me a similar Reading question?",
            "Generate a short original practice item targeting the same skill, not proprietary content.",
            "Give me another Reading question like this one",
            "Can you create a similar practice question for Reading?",
            "similar reading question",
            "ممكن سؤال ريدنج شبه ده؟",
            "هل يمكنك إعطائي سؤال قراءة مشابه؟",
            "هاتلي Reading question شبه ده",
            "اديني سؤال Reading تاني زي ده");

        yield return Assist(
            95, "PRG_READING_TIMING", false, SamiIntentKind.Progress, null,
            "companion_learning_fingerprint",
            "Can you track my Reading timing?",
            "Use platform timing data if available; otherwise explain what can be tracked.",
            "Can you track my Reading time?",
            "Do you keep track of how long I spend on Reading questions?",
            "reading timing tracking",
            "ممكن تحسبلي الوقت اللي باخده في الريدنج؟",
            "هل يمكنك تتبع وقتي في القراءة؟",
            "ممكن تحسب الـ timing بتاعي في الـ Reading؟",
            "عايز اعرف الـ Reading timing بتاعي");

        yield return Assist(
            96, "PRG_READING_COSTLY_QTYPE", false, SamiIntentKind.Progress, null,
            "companion_learning_fingerprint,get_user_recent_attempts",
            "Which Reading question type is costing me the most marks?",
            "Analyse actual attempt history by subskill/question type.",
            "Which type of Reading question loses me the most marks?",
            "What Reading question type am I weakest at?",
            "reading question types costing marks",
            "انهي نوع سؤال في الريدنج بيضيع مني درجات اكتر؟",
            "أي نوع من أسئلة القراءة يكلفني أكبر عدد من الدرجات؟",
            "انهي question type في الـ Reading بيضيعلي marks اكتر؟",
            "أنهي نوع question بيخسرني اكتر marks في الـ Reading؟");

        yield return Assist(
            97, "PLN_READING_PRACTICE_NOW", false, SamiIntentKind.Planning, "reading.practice",
            "companion_next_best_action,companion_continue_last_activity",
            "Open the Reading practice I should do now.",
            "Deep-link to the planned owned task.",
            "Take me to the Reading task I should do now",
            "Which Reading practice should I open right now?",
            "open reading practice now",
            "افتحلي تمرين الريدنج اللي المفروض اعمله دلوقتي",
            "افتح تدريب القراءة الذي يجب أن أقوم به الآن",
            "افتحلي الـ Reading practice اللي المفروض اعمله دلوقتي",
            "وديني على الـ Reading practice دلوقتي");

        yield return Assist(
            98, "PRG_COMPARE_READING_TESTS", false, SamiIntentKind.Progress, null,
            "get_user_recent_attempts",
            "Can you compare my last two Reading tests?",
            "Compare scores/errors/timing from actual records.",
            "How do my last two Reading tests compare?",
            "What is the difference between my two latest Reading tests?",
            "last two reading tests comparison",
            "قارنلي بين آخر اتنين امتحان ريدنج عملتهم",
            "قارن بين آخر اثنين من اختبارات القراءة",
            "قارنلي بين آخر اتنين Reading tests",
            "ايه الفرق بين آخر Reading test و اللي قبله؟");

        yield return Assist(
            99, "PLN_READING_7_DAY_PLAN", false, SamiIntentKind.Planning, "study.plan",
            "companion_preview_study_plan,companion_get_study_plan",
            "Can you make a Reading plan for the next 7 days?",
            "Build personalised plan based on exam date, time and weakness.",
            "Make me a 7-day Reading study plan",
            "Can you plan my Reading for the next 7 days?",
            "Reading plan for one week",
            "reading plan 7 days",
            "اعملي خطة ريدنج لمدة 7 ايام",
            "ضع لي خطة للقراءة لمدة 7 أيام",
            "اعملي Reading plan لـ 7 ايام",
            "عايز Reading study plan لمدة اسبوع");

        yield return Assist(
            100, "CCH_READING_STOP_DOING", false, SamiIntentKind.Coaching, null,
            "companion_learning_fingerprint",
            "What should I stop doing in Reading?",
            "Give evidence-based behaviour to deprioritise based on personal history.",
            "What bad habits should I drop in Reading?",
            "What should I avoid doing in Reading?",
            "stop doing in reading",
            "المفروض اوقف ايه في الريدنج؟",
            "ما الذي عليّ التوقف عنه في القراءة؟",
            "اوقف ايه في الـ Reading؟",
            "لازم ابطل ايه في الـ Reading؟");
    }
}

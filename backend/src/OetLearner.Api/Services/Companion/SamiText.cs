using System.Text;

namespace OetLearner.Api.Services.Companion;

/// <summary>Dominant writing system of a learner message.</summary>
public enum SamiScript
{
    /// <summary>Digits or punctuation only.</summary>
    Neutral,
    Latin,
    Arabic,
    /// <summary>Arabic and English in the same message (code-switching).</summary>
    Mixed,
}

/// <summary>
/// Language layer of the Sami canonical-intent matcher.
///
/// <para>
/// Why this exists. The destination registry's search tokenised on ASCII
/// punctuation and matched English keywords only, so an Arabic or code-switched
/// question ("فين الريكولز بتاعة الـ Listening؟") returned nothing unless the
/// model happened to translate it first. This class turns any of English,
/// Modern Standard / Egyptian Arabic, Franco-Arabic spellings of platform terms
/// and Arabic-English mixtures into the SAME bag of language-neutral concept
/// tokens, so one set of canonical variants serves every wording.
/// </para>
///
/// <para>
/// Pure and allocation-light: no I/O, no culture dependence. The concept lexicon
/// is data; extending coverage means adding a form to a group, never changing
/// the algorithm.
/// </para>
/// </summary>
public static class SamiText
{
    /// <summary>Learner-message script, used to pick the reply language.</summary>
    public static SamiScript DetectScript(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return SamiScript.Neutral;

        var arabic = 0;
        var latin = 0;
        foreach (var c in text)
        {
            if (IsArabicLetter(c)) arabic++;
            else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) latin++;
        }

        var total = arabic + latin;
        if (total == 0) return SamiScript.Neutral;
        if (arabic == 0) return SamiScript.Latin;
        if (latin == 0) return SamiScript.Arabic;

        var arabicShare = (double)arabic / total;
        if (arabicShare >= 0.9) return SamiScript.Arabic;
        if (arabicShare <= 0.1) return SamiScript.Latin;
        return SamiScript.Mixed;
    }

    private static bool IsArabicLetter(char c) => c >= '؀' && c <= 'ۿ' && char.IsLetter(c);

    /// <summary>
    /// Lower-cases, folds Arabic letter variants (alef, ya, ta marbuta), removes
    /// diacritics and tatweel, maps Arabic-Indic digits to ASCII, drops
    /// apostrophes (don't becomes dont) and separates words, punctuation and
    /// the Arabic/Latin boundary with single spaces.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var sb = new StringBuilder(text.Length + 8);
        // Class of the previously emitted character: 'a' Arabic letter, 'l' Latin
        // (or other) letter, 'd' digit, ' ' separator.
        var previous = ' ';

        foreach (var raw in text)
        {
            var c = raw;

            if (c >= '٠' && c <= '٩') c = (char)('0' + (c - '٠'));
            else if (c >= '۰' && c <= '۹') c = (char)('0' + (c - '۰'));

            // Harakat, superscript alef and tatweel carry no lexical meaning here.
            if ((c >= 'ً' && c <= 'ٟ') || c == 'ٰ' || c == 'ـ') continue;

            // don't -> dont, what's -> whats. Dropped, not spaced, so the stem survives.
            if (c == '\'' || c == '’' || c == '‘' || c == '`') continue;

            switch (c)
            {
                case 'أ': // أ
                case 'إ': // إ
                case 'آ': // آ
                case 'ٱ': // ٱ
                    c = 'ا'; // ا
                    break;
                case 'ى': // ى
                case 'ئ': // ئ
                case 'ی': // ی
                    c = 'ي'; // ي
                    break;
                case 'ة': // ة
                    c = 'ه'; // ه
                    break;
                case 'ؤ': // ؤ
                    c = 'و'; // و
                    break;
                case 'ک': // ک
                    c = 'ك'; // ك
                    break;
            }

            char kind;
            if (char.IsLetter(c))
            {
                kind = c >= '؀' && c <= 'ۿ' ? 'a' : 'l';
                c = char.ToLowerInvariant(c);
            }
            else if (char.IsDigit(c))
            {
                kind = 'd';
            }
            else
            {
                kind = ' ';
            }

            if (kind == ' ')
            {
                if (previous != ' ') sb.Append(' ');
                previous = ' ';
                continue;
            }

            // الListening / Listeningال: keep the two scripts as separate tokens.
            if (previous != ' ' && previous != kind && (previous == 'a' || kind == 'a'))
            {
                sb.Append(' ');
            }

            sb.Append(c);
            previous = kind;
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Language-neutral concept tokens for a message: normalised, multi-word
    /// phrases folded, stop words removed, surface forms mapped to concepts,
    /// remaining words lightly stemmed. Order is preserved; duplicates are kept.
    /// </summary>
    public static IReadOnlyList<string> Concepts(string? text)
    {
        var normalized = Normalize(text);
        if (normalized.Length == 0) return Array.Empty<string>();

        var padded = " " + normalized + " ";
        foreach (var (phrase, replacement) in PhraseTable)
        {
            // Two passes: adjacent matches share their boundary space, so a single
            // Replace misses the second of "log in log in".
            padded = padded.Replace(phrase, replacement, StringComparison.Ordinal);
            padded = padded.Replace(phrase, replacement, StringComparison.Ordinal);
        }

        var result = new List<string>();
        foreach (var token in padded.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var folded = StripArabicArticle(token);
            if (StopWords.Contains(folded)) continue;

            if (ConceptByForm.TryGetValue(folded, out var concept))
            {
                if (concept.Length > 0) result.Add(concept);
                continue;
            }

            if (IsScoreToken(folded))
            {
                result.Add("scoretoken");
                continue;
            }

            // A stemmed form can itself be a known surface form (explaining -> explain).
            var stem = Stem(folded);
            result.Add(ConceptByForm.TryGetValue(stem, out var stemConcept) && stemConcept.Length > 0
                ? stemConcept
                : stem);
        }

        return result;
    }

    private static bool IsScoreToken(string token)
    {
        // L350 R310 W360 S380
        if (token.Length != 4) return false;
        var first = token[0];
        if (first != 'l' && first != 'r' && first != 'w' && first != 's') return false;
        return char.IsDigit(token[1]) && char.IsDigit(token[2]) && char.IsDigit(token[3]);
    }

    private static string StripArabicArticle(string token)
    {
        if (token.Length == 0 || token[0] < '؀' || token[0] > 'ۿ') return token;

        foreach (var prefix in ArabicPrefixes)
        {
            if (token.Length - prefix.Length >= 3 && token.StartsWith(prefix, StringComparison.Ordinal))
            {
                return token[prefix.Length..];
            }
        }

        return token;
    }

    private static string Stem(string token)
    {
        if (token.Length == 0 || token[0] >= '؀' && token[0] <= 'ۿ') return token;
        if (token.Length > 4 && token.EndsWith("ies", StringComparison.Ordinal)) return token[..^3] + "y";
        if (token.Length > 5 && token.EndsWith("ing", StringComparison.Ordinal)) return token[..^3];
        if (token.Length > 4 && token.EndsWith("ed", StringComparison.Ordinal)) return token[..^2];
        if (token.Length > 3
            && token.EndsWith("s", StringComparison.Ordinal)
            && !token.EndsWith("ss", StringComparison.Ordinal)
            && !token.EndsWith("us", StringComparison.Ordinal)
            && !token.EndsWith("is", StringComparison.Ordinal))
        {
            return token[..^1];
        }

        return token;
    }

    // Longest first at use time (the table is sorted once, below).
    private static readonly string[] ArabicPrefixes = ["وال", "بال", "كال", "فال", "لل", "ال"];

    private static readonly (string Phrase, string Replacement)[] PhraseTable = BuildPhraseTable();

    private static readonly HashSet<string> StopWords = BuildStopWords();

    private static readonly Dictionary<string, string> ConceptByForm = BuildConceptTable();

    // ─────────────────────────────────────────────────────────────────────────
    // Lexicon. Forms are written the way learners write them; Normalize is
    // applied to every form at start-up, so spelling variants (أ إ آ, ة ه, ى ي)
    // need not be listed twice.
    // ─────────────────────────────────────────────────────────────────────────

    private static (string Phrase, string Replacement)[] BuildPhraseTable()
    {
        var pairs = new (string, string)[]
        {
            // Part A / B / C
            ("part a", "parta"), ("part b", "partb"), ("part c", "partc"),
            ("بارت a", "parta"), ("بارت b", "partb"), ("بارت c", "partc"),
            ("بارت ايه", "parta"), ("بارت بي", "partb"), ("بارت سي", "partc"),
            // sign in / register
            ("log in", "login"), ("log into", "login"), ("logged in", "login"), ("sign in", "login"), ("signed in", "login"),
            ("sign up", "register"), ("create an account", "register"), ("create account", "register"), ("new account", "register"),
            ("set up an account", "register"), ("open an account", "register"),
            ("تسجيل دخول", "login"), ("تسجيل الدخول", "login"),
            ("تسجيل حساب", "register"), ("حساب جديد", "register"),
            ("انشاء حساب", "register"), ("عمل حساب", "register"), ("اعمل حساب", "register"),
            ("اسجل حساب", "register"),
            // log out
            ("log out", "logout"), ("logged out", "logout"), ("signed out", "logout"), ("sign out", "logout"), ("kicked out", "logout"),
            ("تسجيل خروج", "logout"), ("تسجيل الخروج", "logout"),
            ("خرجني", "logout"), ("طلعني من", "logout"),
            // forgot password
            ("forgot my password", "forgot password"), ("forgotten password", "forgot password"), ("reset password", "forgot password"),
            ("reset my password", "forgot password"), ("change my password", "forgot password"), ("lost my password", "forgot password"),
            ("نسيت كلمه السر", "forgot password"), ("نسيت كلمه المرور", "forgot password"),
            ("نسيت الباسورد", "forgot password"), ("نسيت الباسوورد", "forgot password"),
            ("اغير الباسورد", "forgot password"), ("اغير الباسوورد", "forgot password"), ("تغيير الباسورد", "forgot password"),
            ("غير الباسورد", "forgot password"), ("اغير كلمه السر", "forgot password"), ("اغير كلمه المرور", "forgot password"),
            ("تغيير كلمه المرور", "forgot password"), ("تغيير كلمه السر", "forgot password"), ("اعيد تعيين كلمه المرور", "forgot password"),
            ("كلمه السر", "password"), ("كلمه المرور", "password"), ("الرقم السري", "password"),
            // one-time code
            ("one time code", "otp"), ("one time password", "otp"), ("verification code", "otp"), ("security code", "otp"), ("sign in code", "otp"),
            ("كود التحقق", "otp"), ("رمز التحقق", "otp"), ("كود التفعيل", "otp"),
            // Tutor Book
            ("tutor book", "tutorbook"), ("tutor s book", "tutorbook"), ("tutors book", "tutorbook"),
            ("تيوتر بوك", "tutorbook"), ("تيوتر كتاب", "tutorbook"),
            ("كتاب تيوتر", "tutorbook"), ("كتاب التيوتر", "tutorbook"),
            ("كتاب توتر", "tutorbook"),
            // "Tutor Book of Recalls" / "latest recalls book": the owner's name for the Tutor Book product (D-016).
            // They fold to TWO concepts (tutorbook + recall) so they stay distinct from the plain "Tutor Book" location
            // intent and from the Listening Recalls page, which has no tutorbook concept.
            ("tutor book of free recalls", "tutorbook recall"), ("tutor book free recalls", "tutorbook recall"),
            ("tutor book of recalls", "tutorbook recall"), ("tutorbook of recalls", "tutorbook recall"),
            ("tutor book recalls", "tutorbook recall"), ("tutor book of recall", "tutorbook recall"),
            ("book of recalls", "tutorbook recall"), ("book of recall", "tutorbook recall"),
            ("recalls book", "tutorbook recall"), ("recall book", "tutorbook recall"), ("recalls books", "tutorbook recall"),
            ("latest recalls", "tutorbook recall"), ("newest recalls", "tutorbook recall"),
            ("كتاب الريكولز", "tutorbook recall"), ("كتاب ريكولز", "tutorbook recall"), ("كتاب الريكولات", "tutorbook recall"),
            ("كتاب ريكولات", "tutorbook recall"), ("كتاب الريكالز", "tutorbook recall"), ("كتاب ريكالز", "tutorbook recall"),
            ("بوك الريكولز", "tutorbook recall"), ("بوك ريكولز", "tutorbook recall"), ("بوك الريكالز", "tutorbook recall"),
            ("احدث ريكولز", "tutorbook recall"), ("احدث الريكولز", "tutorbook recall"), ("احدث recalls", "tutorbook recall"),
            ("احدث الريكالز", "tutorbook recall"),
            ("ketab recalls", "tutorbook recall"), ("kitab recalls", "tutorbook recall"), ("ketab el recalls", "tutorbook recall"),
            ("kitab el recalls", "tutorbook recall"),
            // role play / mock / correction session
            ("role play", "roleplay"), ("role-play", "roleplay"), ("role plays", "roleplay"),
            ("رول بلاي", "roleplay"), ("رولبلاي", "roleplay"), ("لعب ادوار", "roleplay"),
            ("correction session", "correctionsession"), ("correction sessions", "correctionsession"),
            ("جلسه تصحيح", "correctionsession"), ("حصه تصحيح", "correctionsession"),
            ("سيشن تصحيح", "correctionsession"),
            ("live session", "liveclass"), ("live sessions", "liveclass"), ("live class", "liveclass"), ("live classes", "liveclass"),
            ("weekly session", "liveclass"), ("weekly sessions", "liveclass"), ("weekly live", "liveclass"),
            ("لايف سيشن", "liveclass"), ("حصه لايف", "liveclass"), ("حصص لايف", "liveclass"),
            ("جلسات مباشره", "liveclass"), ("جلسه مباشره", "liveclass"),
            // Dr Ahmed / Dr Hesham
            ("dr ahmed hesham", "drhesham"), ("doctor ahmed hesham", "drhesham"), ("dr ahmed", "drhesham"), ("dr hesham", "drhesham"),
            ("doctor ahmed", "drhesham"), ("doctor hesham", "drhesham"), ("dr ahmad", "drhesham"),
            ("دكتور احمد هشام", "drhesham"), ("دكتور احمد", "drhesham"), ("دكتور هشام", "drhesham"),
            ("د احمد", "drhesham"), ("د هشام", "drhesham"), ("الدكتور احمد", "drhesham"),
            // exam context
            ("real exam", "realexam"), ("actual exam", "realexam"), ("official exam", "realexam"), ("real oet", "realexam"),
            ("real test", "realexam"), ("actual test", "realexam"), ("exam room", "realexam"),
            ("الامتحان الحقيقي", "realexam"), ("امتحان حقيقي", "realexam"),
            ("الامتحان الفعلي", "realexam"), ("الامتحان الرسمي", "realexam"),
            ("امتحان الاوي اي تي", "realexam"),
            ("full course", "fullcourse"), ("full courses", "fullcourse"), ("crash course", "crashcourse"), ("crash courses", "crashcourse"),
            ("الفول كورس", "fullcourse"), ("الكراش كورس", "crashcourse"), ("كراش كورس", "crashcourse"),
            // Arabic words whose meaning changes once the article is stripped, or that are idioms.
            ("اليوم", "today"), ("نقاط الضعف", "weak"), ("نقاط القوه", "strong"), ("نقاط القوة", "strong"),
            ("نقاط قوتي", "strong"), ("نقاط ضعفي", "weak"),
            ("فول كورس", "fullcourse"), ("كراش كورس", "crashcourse"),
            ("basic english", "basicenglish"), ("general english", "basicenglish"),
            ("بيسك انجلش", "basicenglish"), ("بيسك انجليش", "basicenglish"),
            ("انجليزي اساسي", "basicenglish"), ("انجليزى اساسى", "basicenglish"),
            // durations
            ("a month", "30 day"), ("one month", "30 day"), ("1 month", "30 day"), ("a week", "7 day"), ("one week", "7 day"), ("1 week", "7 day"),
            ("two weeks", "14 day"), ("2 weeks", "14 day"), ("two months", "60 day"), ("2 months", "60 day"), ("three days", "3 day"),
            ("يومين", "2 day"), ("شهرين", "60 day"), ("اسبوعين", "14 day"),
            ("ساعتين", "2 hour"), ("ثلاثة ايام", "3 day"), ("ثلاثه ايام", "3 day"),
            ("شهر واحد", "30 day"), ("اسبوع واحد", "7 day"),
            // Writing assessment / dedicated product
            ("writing assessment", "writingassessment"), ("writing assessments", "writingassessment"),
            ("تقييم الرايتنج", "writingassessment"),
            // Arabic multiword platform terms
            ("الصفحه الرئيسيه", "dashboard"), ("الصفحه الاولي", "dashboard"),
            ("لوحه التحكم", "dashboard"), ("الداش بورد", "dashboard"),
            ("exam date", "examdate"), ("test date", "examdate"), ("موعد الامتحان", "examdate"),
            ("تاريخ الامتحان", "examdate"), ("ميعاد الامتحان", "examdate"),
            ("target score", "targetscore"), ("target grade", "targetscore"), ("السكور المستهدف", "targetscore"),
            ("الدرجه المستهدفه", "targetscore"), ("الدرجه المطلوبه", "targetscore"),
            ("dont know", "unsure"), ("not sure", "unsure"), ("مش متاكد", "unsure"), ("مش متأكد", "unsure"),
        };

        var table = new List<(string Phrase, string Replacement)>(pairs.Length);
        foreach (var (phrase, replacement) in pairs)
        {
            var normalizedPhrase = Normalize(phrase);
            if (normalizedPhrase.Length == 0) continue;
            table.Add((" " + normalizedPhrase + " ", " " + replacement + " "));
        }

        // Longest phrase first so "dr ahmed hesham" wins over "dr ahmed".
        table.Sort((a, b) => b.Phrase.Length.CompareTo(a.Phrase.Length));
        return table.ToArray();
    }

    private static HashSet<string> BuildStopWords()
    {
        const string english =
            "a an the is are was were am be been being do does did done will would shall should can could may might must "
            + "i me my mine myself we our us you your yours he she it its they them their this that these those there here "
            + "to of in on at for from by with about as into than then so if or and but please pls plz kindly just also too "
            + "very really actually currently still already again any some tell let know need want wanna like got "
            + "im ive id ill whats wheres hows whos thats theres hello hi hey thanks thank ok okay sorry "
            + "much more most such own same other another each both few";
        const string arabic =
            "في فى من الى الي على علي عن مع هو هي هى "
            + "ده دي دى دا هذا هذه هاذا ذلك تلك هناك هنا "
            + "بتاع بتاعي بتاعتي بتاعه بتاعت انا انت انتي احنا نحن "
            + "هل يا لو سمحت ممكن لازم عايز عاوز عايزه عاوزه عايزين "
            + "اريد محتاج محتاجه ابغي بدي ياريت فضلك شكرا "
            + "اهلا مرحبا السلام عليكم ان كان كل اللي الذي التي "
            + "دول طيب يعني بس كده كدا تاني ايضا كمان جدا اوي قوي خالص "
            + "تماما فعلا بقي بقى بقا ازيك اهلين ما و ب ل ك ال";

        const string franco =
            "el al 3ayez 3ayzah 3ayza 3ayz 3ayeza 3ayzeen ana enta enti ehna da di dah dih dy dol dool "
            + "bta3 bta3a bta3ty bta3ti bta3et beta3 beta3a beta3ty beta3ti beta3et beta3at bta3at "
            + "3and 3andy ma3aya keda kda tany awy awi khalas ya3ny yani tayeb men fi fe 3la 3ala ela ma3 aw bs bas";

        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in english.Split(' ', StringSplitOptions.RemoveEmptyEntries)) set.Add(word);
        foreach (var word in franco.Split(' ', StringSplitOptions.RemoveEmptyEntries)) set.Add(word);
        foreach (var word in arabic.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            set.Add(StripArabicArticle(Normalize(word)));
        }

        return set;
    }

    private static Dictionary<string, string> BuildConceptTable()
    {
        // concept, then every surface form (single tokens only; multi-word forms
        // live in the phrase table above).
        var groups = new (string Concept, string Forms)[]
        {
            // ── navigation cues ───────────────────────────────────────────
            ("nav", "where wheres find finding locate location located open opens opening show take go launch link links url click navigate direct reach "
                + "فين وين اين مكان افتح افتحلي فتح وديني خدني وصلني ورني "
                + "اعرض اعرضلي اروح روح لاقي الاقي الاقيه الاقيها اجد ابحث رابط لينك "
                + "لينكه الدخول اوصل نفتح تفتح يفتح هنفتح "
                + "fein feen fen fin wein warini warrini wareeni efta7 efta7li ofta7 wadini waddini khodni khdni"),
            ("how", "how hows ازاي ازى كيف كيفيه ezay ezzay izay ezai izzay"),
            ("what", "what which ايه ماذا شو ايش اي اى انهي ايهما eh eih ayh"),
            ("why", "why ليه ليش لماذا لما ليه علشان leh leih lih"),
            ("when", "when امتي متي امتى emta imta"),
            ("who", "who مين meen"),
            ("not", "not no never cant cannot cant couldnt wont dont doesnt didnt isnt arent wasnt unable without "
                + "مش مو لا لن لم بدون ماشي mesh mish msh mosh"),
            ("start", "start starting begin beginning kick launch ابدا ابدأ بدايه هابدا نبدا ابدي ابداء ebda ebda2 abda abda2 hebda2"),
            ("continue", "continue resume carry proceed كمل كملني اكمل نكمل تابع استئناف نكمل"),
            ("next", "next following بعده التالي التاليه بعدين بعد"),
            ("back", "back return home رجعني ارجع رجوع الرئيسيه الرئيسية"),

            // ── platform entities ────────────────────────────────────────
            ("sami", "sami samy sammy companion chatbot chat bot assistant سامي سامى ساميه مساعد المساعد شات شاتبوت بوت"),
            ("dashboard", "dashboard homepage داشبورد الرئيسيه"),
            ("notification", "notification notifications notify alert alerts bell اشعار اشعارات الاشعارات اشعاراتي نوتيفيكيشن نوتفكيشن"),
            ("profile", "profile account settings setting preferences بروفايل البروفايل حسابي حساب اعدادات الاعدادات اعداداتي الملف بياناتي hesaby 7esaby hesab 7esab"),
            ("profession", "profession career specialty specialisation specialization field التخصص تخصصي مهنه مهنتي المهنه"),
            ("goal", "goal goals target aim objective هدف اهداف هدفي المستهدف المستهدفه"),
            ("examdate", "examdate"),
            ("targetscore", "targetscore"),
            ("exam", "exam exams test tests oet examination امتحان الامتحان امتحانات اختبار الاختبار اوايتي او اي تي emtehan emte7an emt7an imtihan emtihan"),
            ("realexam", "realexam official actual real genuine live حقيقي حقيقى فعلي رسمي الحقيقي"),
            ("now", "now immediately right currently الان دلوقتي حالا دلوقت حاليا دلوقتى delwa2ty delwa2ti dilwa2ty delwaty dilwati"),
            // "اليوم" (today) is folded by the phrase table; once the article is stripped it would
            // be indistinguishable from "يوم" (a day), which is a different question.
            ("today", "today النهارده انهارده النهاردة انهاردة naharda elnaharda enaharda"),
            ("tomorrow", "tomorrow tmrw غدا بكره بكرا بكرة بكره غداً bokra bukra bokrah"),
            ("tonight", "tonight night evening الليله الليلة بالليل ليل"),
            ("yesterday", "yesterday امبارح امس"),
            ("day", "day days daily يوم ايام يوميا يومي"),
            ("week", "week weeks weekly weekend اسبوع اسابيع اسبوعي اسبوعيه الاسبوع ويكند اجازه"),
            ("month", "month months monthly شهر شهور اشهر شهري"),
            ("hour", "hour hours hr hrs ساعه ساعات ساعة"),
            ("minute", "minute minutes min mins دقيقه دقايق دقائق دقيقة"),
            ("1", "one single واحد واحده"),
            ("2", "two twice اثنين اتنين"),
            ("3", "three ثلاثه تلاته"),
            ("4", "four اربعه اربعة"),
            ("5", "five خمسه خمسة"),
            ("7", "seven سبعه سبعة"),
            ("14", "fourteen اربعه عشر اربعة عشر"),
            ("30", "thirty ثلاثين تلاتين"),

            // ── subtests ─────────────────────────────────────────────────
            ("listening", "listening listen listens ليسننج ليستننج ليسينينج لسننج ليسنج لستننج ليسنينج "
                + "استماع سماع الاستماع ليسنن لسنينج لسننق ليسننق"),
            ("reading", "reading read reads ريدنج ريدينج ريدينق ريدنق قراءه قرايه القراءه قرائه"),
            ("writing", "writing write writes رايتنج رايتينج رايتنق كتابه الكتابه ريتنج رايتينق"),
            ("speaking", "speaking speak speaks سبيكنج سبيكينج سبيكينق تحدث التحدث كلام الكلام سبيكنق محادثه"),
            ("parta", "parta"), ("partb", "partb"), ("partc", "partc"),
            ("part", "part parts section بارت جزء الجزء قسم"),
            ("pronunciation", "pronunciation pronounce pronouncing mispronounce mispronouncing accent نطق النطق بروننسييشن لكنه اللكنه"),
            ("grammar", "grammar grammatical article articles tense tenses preposition prepositions جرامر قواعد القواعد جرامار"),
            ("vocabulary", "vocabulary vocab words word terms term lexis spelling spell misspell مفردات كلمات كلمه المفردات فوكاب تهجئه هجاء"),

            // ── resources ────────────────────────────────────────────────
            ("recall", "recall recalls recalled recalling ريكول ريكولز ريكولات ريكال ريكالز ريكولس ريكوولز ريكوللز ريكالات ريكولل"),
            ("tutorbook", "tutorbook tutorbooks tutors تيوتربوك توتربوك تيوتر توتر تيتور"),
            ("book", "book books booklet كتاب كتب بوك بوكلت الكتاب"),
            ("dictionary", "dictionary dictionaries dict glossary قاموس ديكشنري ديكشنرى دكشنري معجم القاموس دكشنرى"),
            ("video", "video videos recording recordings recorded lecture lectures lesson lessons فيديو فيديوهات فديو فيديوات محاضره محاضرات درس دروس شرح شروحات تسجيلات تسجيل"),
            ("audio", "audio audios sound sounds listening_audio اوديو اوديوهات صوت صوتيات اصوات اوديوهات صوتي ملفاتصوت"),
            ("script", "script scripts transcript transcripts سكربت سكريبت نص نصوص تفريغ"),
            ("answer", "answer answers key keys solution solutions اجابه اجابات الاجابات الاجابه حل حلول اجوبه الاجوبه الحلول"),
            ("material", "material materials resource resources pdf pdfs file files notes handout handouts worksheet worksheets "
                + "ماتيريال ماتريال مواد ماده ملفات ملف ملازم نوتس المواد مصادر بي دي اف"),
            ("course", "course courses curriculum program programme كورس كورسات الكورس دوره دورات الدوره منهج برنامج"),
            ("fullcourse", "fullcourse"), ("crashcourse", "crashcourse crash كراش"), ("basicenglish", "basicenglish"),
            ("workshop", "workshop workshops ورشه ورش ورشة وركشوب ووركشوب"),
            ("liveclass", "liveclass class classes session sessions كلاس كلاسات سيشن سيشنز حصه حصص لايف مباشر مباشره مباشرة"),
            ("correctionsession", "correctionsession"),
            ("drhesham", "drhesham hesham ahmed هشام احمد الدكتور"),
            ("mock", "mock mocks simulation simulator موك موكات ماك سيميوليشن"),
            ("practice", "practice practise practices practising practicing drill drills exercise exercises train training trainer "
                + "تدريب تدريبات ممارسه تمارين تمرين دربني درب اتدرب براكتيس tamreen tamarin tadreb tadrib"),
            ("paper", "paper papers بيبر ورقه ورق"),
            ("dictation", "dictation dictate املاء املائي ديكتيشن"),
            ("history", "history submissions submission previous past old earlier archive سجل السجل سابق سابقه السابقه السابق قديم القديمه سابقات الماضي adima adim"),
            ("last", "last latest recent recently اخر آخر الاخير الاخيره اخره اخره"),
            ("result", "result results outcome outcomes report reports نتيجه نتايج نتائج النتيجه النتايج تقرير تقارير natiga natigt nateg nata2eg"),
            ("score", "score scores scoring mark marks band bands درجه درجات سكور سكورات الدرجه الدرجات السكور باند daraga daragat"),
            ("scoretoken", "scoretoken"),
            ("progress", "progress improvement improvements improved improve improving better growth trend تقدم التقدم تحسن تحسين اتحسن احسن تطور"),
            ("weak", "weak weakness weaknesses weakest struggle struggling poor ضعف ضعيف ضعيفه الضعف ضعيفة"),
            ("strong", "strong strongest strength strengths stronger"),
            ("mistake", "mistake mistakes error errors wrong incorrect غلط غلطات اخطاء خطا اخطائي الغلط الاخطاء غلطاتي"),
            ("feedback", "feedback comment comments review فيدباك ملاحظات الملاحظات تعليق"),

            // ── account and access ──────────────────────────────────────
            ("login", "login signin logon دخول ادخل ادخله تسجيلالدخول لوجن لوجين اسجلدخول"),
            ("register", "register registration signup enrol enroll enrolment تسجيلجديد رجستر ريجستر اسجل اسجله اشتراكجديد"),
            ("logout", "logout signout خروج لوجاوت"),
            ("forgot", "forgot forget forgotten forgetting lost نسيت نسينا ضاع ضيعت نسى"),
            ("password", "password passwords passcode باسورد باسوورد باسوردي الباسورد باسوردى bassword basword"),
            ("otp", "otp code codes verification verify verified email اوتيبي كود الكود كودات رمز الرمز تحقق التحقق ايميل الايميل تفعيل التفعيل"),
            ("receive", "receive receiving received arrive arrives arrived getting delivered وصل يوصل بيوصل جاني استلم استلام بيجي بيجيني هيوصل استقبل"),
            ("device", "device devices laptop computer pc browser جهاز اجهزه الاجهزه لابتوب كمبيوتر متصفح الجهاز اجهزتي"),
            ("phone", "phone phones mobile smartphone iphone android ios tablet موبايل تليفون هاتف جوال ايفون اندرويد فون الموبايل الهاتف تابلت"),
            ("app", "app apps application تطبيق التطبيق ابليكيشن اب"),
            ("web", "web website site webapp موقع الموقع ويب"),
            ("support", "support contact helpdesk ticket staff team admin دعم الدعم تواصل اتواصل خدمه مساعده المساعده الاداره مسؤول المسؤول اكلم da3m mosa3da mosa3ada"),
            ("package", "package packages subscription subscriptions subscribed plan_billing bundle bundles product products باقه باقات الباقه الباقات باكدج باكج اشتراك اشتراكي الاشتراك باقتي منتج"),
            ("plan", "plan plans planning planner schedule timetable roadmap خطه خطتي الخطه جدول جدولي الجدول خطط khetta khetty khetetty 5etta 5etty khatta gadwal gadwaly"),
            ("study", "study studying studied studies revise revision review prepare preparing preparation مذاكره اذاكر ذاكر دراسه ادرس مراجعه اذاكره تحضير اتحضر مذاكرتي mozakra mozakrah muzakra mazakra azaker azakr zaker mozakrety mozakrty"),
            ("expire", "expire expires expired expiry expiration expiring end ends ended valid validity until lapse lapses "
                + "ينتهي تنتهي انتهاء انتهت يخلص تخلص هتخلص هيخلص صلاحيه صلاحيته ينتهى تنتهى انتهاءه الصلاحيه"),
            ("remain", "remain remaining remains left leftover balance باقي فاضل فضل متبقي المتبقي باقيه رصيد رصيدي"),
            ("include", "include includes included including contain contains contained cover covers covered comes grants يشمل بتشمل مشمول يتضمن متضمن بيشمل فيه داخل بتتضمن تشمل محتوي"),
            ("have", "have has own owned bought buy purchase purchased paid subscribed hold عندي معايا مملوك اشتريت شريت اشتري اشترى اشتركت دفعت مالك عندى عند"),
            ("access", "access accessible entitled entitlement allowed permission permitted authorised authorized صلاحيات مسموح اذن تصريح وصول الوصول متاح متاحه"),
            ("denied", "denied deny refused blocked locked restricted forbidden error failed failing ممنوع مرفوض رفض محظور مقفل خطا فشل مشمسموح"),
            ("see", "see seeing visible visibility appear appears showing missing disappeared hidden شايف اشوف ظاهر يظهر ارى اري نشوف شايفه مختفي اختفى ظاهره"),
            ("credit", "credit credits balance allowance attempts attempt tokens كريدت كريديت الكريدت نقاط محاوله محاولات فرصه فرص"),
            ("letter", "letter letters referral رساله رسايل خطاب ليتر ليترز الرساله رسالتي خطابي الخطاب"),
            ("submit", "submit submitted submitting upload send sent ابعت ابعث ارسل ارفع رفع تسليم سلم اسلم"),
            // Nouns only. The verbs (assess, evaluate, grade ...) belong to `correct` above so a
            // request to grade a letter is not confused with asking where to submit one.
            ("assessment", "assessment assessments evaluation تقييم التقييم اسسمنت اسسمنتس"),
            // Grading and correcting are one concept on purpose: what separates the
            // refused request from the allowed one is WHAT is handed over (a whole
            // letter, or a sentence/paragraph), never the verb.
            ("correct", "correct correcting correction corrected corrections fix fixing proofread proofreading edit rewrite rewriting "
                + "grade grades grading graded rate rating assess assessed assessing evaluate evaluating marking marked "
                + "صحح تصحيح صححها صححلي عدل عدللي اصلح اصلحلي اعد اكتبها تعديل "
                + "قيم قيمها قيملي قيمي ندرس تقييمه"),
            ("whole", "whole entire full complete completely all everything overall total كامل كامله كله كلها بالكامل الكل جميع كاملة الكامله"),
            ("sentence", "sentence sentences phrase clause جمله جمل الجمله جملتي عباره"),
            ("paragraph", "paragraph paragraphs para فقره فقرات بارجراف الفقره فقرتي"),
            ("copy", "copy reproduce reproduction paste duplicate dump transcribe_all انسخ انسخلي نسخ اكتبلي اكتب هات الصق اكتبها اكتبه"),
            ("summarize", "summarise summarize summary summarising summarizing outline overview recap لخص لخصلي ملخص تلخيص لخصه ملخصه"),
            ("said", "said say says saying explained explain explains taught teach teaches mention mentioned قال بيقول قاله اتكلم شرح بيشرح شرحه لخص قالت اشرح اشرحلي فسر فسرلي"),
            ("roleplay", "roleplay roleplays pretend act acting imagine simulate تمثيل مثل تخيل اعتبر اعتبرني مثلي نمثل"),
            ("patient", "patient patients interlocutor مريض المريض مرضى مريضه"),
            ("card", "card cards scenario scenarios كارت كروت بطاقه كارد الكارت الكارد"),
            ("nursing", "nursing nurse nurses تمريض ممرض ممرضه نرس التمريض تمريضي"),
            ("medicine", "medicine medical doctor physician gp طب طبيب الطب ميديسين ميديكال دكتور طبي"),
            ("pharmacy", "pharmacy pharmacist صيدله صيدلي فارماسي الصيدله صيدلاني"),
            ("otherprofession", "dentistry dentist physiotherapy physio radiography optometry veterinary اسنان علاجطبيعي طبيعي"),
            ("unsure", "unsure uncertain unclear unknown غيرمتاكد غيرواضح"),
            ("unreadable", "unreadable illegible blurry blurred noisy noise faint مشواضح مشواضحه مشواضح ضبابي ضوضاء مشوش مشوشه"),
            ("image", "image images screenshot screenshots photo photos picture pictures scan scanned scanning صوره صور سكرين سكرينشوت اسكرين ممسوح ممسوحه سكان"),
            ("handwriting", "handwriting handwritten خطيد بخط مكتوب بخطيد"),
            ("pdf", "pdf"),
            ("voice", "voice recording voicenote voicenotes فويس صوتي صوتيه ملاحظهصوتيه تسجيلصوتي فويسات"),
            ("arabic", "arabic arabian عربي عربيه العربيه مصري مصريه عربى المصري"),
            ("english", "english british انجليزي انجليزيه انكليزي انجلش انجليش"),
            ("save", "save saved saving remember memorise memorize store احفظ احفظها اتذكر فكر تذكر سجل خزن اكتبها احفظلي تذكرلي"),
            ("forget", "unlearn erase delete remove clear wipe امسح امسحلي انسى انسي اشطب اشطبها احذف احذفها ازل"),
            ("preference", "preference preferences style language prefer تفضيل افضل أفضل افضللاشرح"),
            ("availability", "available availability free spare متاح متاحه فاضي فاضيه فراغ اوقاتي"),
            ("shift", "shift shifts night work working busy travelling traveling travel trip شيفت نايت سفر اسافر مسافر شغل اشتغل مشغول سفريه رحله"),
            ("missed", "missed miss skipped skip behind overdue late فات فاتني تأخرت متاخر غاب غبت ماذاكرتش تخلفت"),
            ("moved", "moved move postponed postpone earlier later rescheduled reschedule delayed changed change update updated اتغير تغير اتقدم اتاجل تاجل تقدم تأجل غير حدث تحديث عدل"),
            ("priority", "priority priorities prioritise prioritize important focus main first top biggest اولويه اولويات مهم اهم اول اولا ركز اركز"),
            ("stop", "stop stopping avoid quit drop skip_it deprioritise وقف اوقف توقف بطل ابعد اترك اهمل"),
            ("passed", "passed pass passing succeeded success نجحت نجح نجاح عديت عديته"),
            ("resit", "resit retake retaking again repeat resitting اعاده اعيد اعادة مره تانيه اعدادة"),
            ("compare", "compare comparison versus difference differences between قارن مقارنه قارنلي الفرق بين"),
            ("conflict", "conflict conflicts contradict contradicts contradiction mismatch disagree disagrees different wrong_info يتعارض تعارض مختلف مختلفه مشمظبوط غلط متناقض"),
            ("website", "website site portal الموقع موقعكم"),
            ("transcribe", "transcribe transcription transcript voice_transcript فرغ تفريغ فرغلي اكتب ماقلته قلت"),
            ("privacy", "privacy private transient temporarily temporary keep retain retention storing stored خصوصيه خاص مؤقت مؤقتا تخزين تخزن تحفظ"),
        };

        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (concept, forms) in groups)
        {
            foreach (var form in forms.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                // Lookups happen AFTER the Arabic article is stripped from the input
                // token, so the stored form must be stripped the same way.
                var key = StripArabicArticle(Normalize(form));
                if (key.Length == 0 || key.Contains(' ')) continue;
                // First declaration wins, so an ambiguous form keeps its primary meaning.
                table.TryAdd(key, concept);
            }
        }

        return table;
    }
}

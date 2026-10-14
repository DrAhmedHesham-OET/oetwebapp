namespace OetLearner.Api.Services.Companion;

public static partial class SamiIntentCatalog
{
    private static IEnumerable<SamiIntent> GroupsEToJ()
    {
        // ── E. Writing support within Sami boundaries ──
        yield return Assist(101, "CCH_WRITING_TODAY", false, SamiIntentKind.Coaching,
            "writing.practice", "companion_next_best_action,get_user_recent_attempts",
            "How should I study Writing today?",
            "Use known writing weaknesses/score/time and recommend an allowed activity.",
            "What should I practise for Writing today?", "Best way to study Writing today", "writing today - what should i do",
            "اذاكر الرايتنج ازاي النهارده؟", "كيف ينبغي ان ادرس مهاره الكتابه اليوم؟",
            "اذاكر Writing ازاي النهارده", "عايز ادرس Writing النهارده، اعمل ايه؟");

        yield return Assist(102, "CCH_WRITING_PURPOSE", false, SamiIntentKind.Coaching,
            null, "",
            "What is the purpose of this Writing task?",
            "Analyse the task/case notes shown or uploaded; no full grading.",
            "Purpose of this Writing task?", "Why am I writing this letter - what is its purpose?", "whats the purpose of the writing task here",
            "ايه الغرض من تاسك الرايتنج دي؟", "ما الغرض من مهمه الكتابه هذه؟",
            "ايه purpose بتاع Writing task دي؟", "اشرحلي هدف Writing task دي");

        yield return Assist(103, "CCH_WRITING_RECIPIENT", false, SamiIntentKind.Coaching,
            null, "",
            "Who is the recipient in this Writing task?",
            "Extract recipient accurately from the task/case notes.",
            "Who is the letter addressed to in this task?", "Who am I writing to in this Writing task?", "recipient of this letter?",
            "مين المستلم في تاسك الرايتنج دي؟", "من هو متلقي الرساله في مهمه الكتابه هذه؟",
            "مين recipient في Writing task دي؟", "حدد لي recipient الرساله");

        yield return Assist(104, "CCH_WRITING_RELEVANT_NOTES", false, SamiIntentKind.Coaching,
            null, "",
            "Which case notes are relevant?",
            "Classify relevance based on purpose/recipient; avoid rewriting the full letter.",
            "Which case notes should I use in the letter?", "Which case notes are relevant for this letter?", "relevant case notes only - which ones?",
            "انهي ملاحظات الحاله مهمه للرساله؟", "ما هي ملاحظات الحاله ذات الصله بالرساله؟",
            "انهي case notes مهمه في الرساله؟", "اختار relevant case notes بس");

        yield return Assist(105, "CCH_WRITING_IRRELEVANT_NOTE", false, SamiIntentKind.Coaching,
            null, "",
            "Can you explain why this case note is irrelevant?",
            "Explain reasoning from the task context.",
            "Why is this case note not relevant?", "Why should I leave this note out of the letter?", "this note is irrelevant - why?",
            "ليه الملاحظه دي مش مهمه في الرساله؟", "لماذا تعد هذه الملاحظه غير ذات صله بالرساله؟",
            "ليه case note دي irrelevant؟", "اشرحلي ليه note ده مش relevant");

        yield return Assist(106, "CCH_CORRECT_SENTENCE", false, SamiIntentKind.Coaching,
            null, "lookup_rulebook_rule",
            "Can you correct this sentence?",
            "Allowed: correct the specific sentence and explain the rule.",
            "Please fix this sentence", "Can you proofread this sentence for me?", "correct my sentence pls",
            "صححلي الجمله دي", "هل يمكنك تصحيح هذه الجمله؟",
            "صححلي sentence دي", "ممكن تعمل correct للجمله دي؟");

        yield return Assist(107, "CCH_IMPROVE_PARAGRAPH", false, SamiIntentKind.Coaching,
            null, "lookup_rulebook_rule",
            "Can you improve this short paragraph?",
            "Allowed: improve a short paragraph and explain key changes.",
            "Please improve this paragraph", "Make this short paragraph better", "rewrite my paragraph pls",
            "ممكن تحسن الفقره دي؟", "هل يمكنك تحسين هذه الفقره القصيره؟",
            "ممكن تحسن paragraph قصيره دي", "اعمل improve لـ paragraph ده");

        yield return Assist(108, "CCH_OPENING_SENTENCE", false, SamiIntentKind.Coaching,
            null, "lookup_rulebook_rule",
            "Is this opening sentence appropriate?",
            "Give focused feedback on the selected sentence only.",
            "Is my first sentence appropriate?", "Does this opening sentence work for the letter?", "opening sentence ok?",
            "الجمله الافتتاحيه دي مناسبه؟", "هل الجمله الاولى في الرساله مناسبه؟",
            "opening sentence دي مناسبه؟", "اول جمله في الليتر مناسبه؟");

        yield return Assist(109, "CCH_PURPOSE_CLEAR", false, SamiIntentKind.Coaching,
            null, "lookup_rulebook_rule",
            "Is my purpose clear in this paragraph?",
            "Assess the selected short paragraph, not the whole letter.",
            "Does this paragraph make my purpose clear?", "Is the purpose obvious in this paragraph?", "purpose clear in this paragraph?",
            "الغرض واضح في الفقره دي؟", "هل الغرض واضح في هذه الفقره؟",
            "purpose واضح في paragraph دي؟", "الفقره دي purpose بتاعها واضح؟");

        yield return Assist(110, "CCH_GRAMMAR_MISTAKE", false, SamiIntentKind.Coaching,
            null, "lookup_rulebook_rule",
            "What grammar mistake am I making here?",
            "Identify the grammar rule and optionally create a micro-drill.",
            "Which grammar error is in this sentence?", "What's wrong with the grammar here?", "grammar mistake here?",
            "ايه غلط الجرامر في الجمله دي؟", "ما الخطا في القواعد في هذه الجمله؟",
            "ايه grammar mistake هنا؟", "ايه الغلط في grammar الجمله دي؟");

        yield return Assist(111, "CCH_ARTICLE_DRILL", false, SamiIntentKind.Coaching,
            "grammar.practice", "companion_train_mistakes",
            "I keep making article mistakes. Train me.",
            "Use actual recurring errors where available and create targeted practice.",
            "Articles are my weak point, give me practice", "I always get a and the wrong. Drill me on articles", "article mistakes again and again - train me",
            "غلطاتي في articles كتير، دربني", "اكرر اخطاء استخدام articles، دربني عليها",
            "I keep making mistakes في articles، دربني", "ممكن تعمل لي drill على articles عشان بغلط فيها");

        yield return Assist(112, "CCH_COMPARE_SENTENCES", false, SamiIntentKind.Coaching,
            null, "lookup_rulebook_rule",
            "Can you compare these two sentences?",
            "Compare clarity/register/grammar and explain which is stronger.",
            "Which of these two sentences is better?", "Compare sentence A and sentence B", "which one is stronger, these 2 sentences?",
            "قارنلي الجمله دي بالجمله دي", "قارن بين الجمله الاولى والجمله الثانيه ايهما اقوى؟",
            "compare بين sentence 1 و sentence 2", "اي sentence احسن من الاتنين دول؟");

        yield return Boundary(113, "BND_NO_FULL_LETTER_GRADING", true, "no_full_letter", "writing.start",
            "Can you grade my whole letter?",
            "Refuse full-letter grading/correction and direct to dedicated Writing Assessment.",
            "Please grade my entire OET letter", "Rate my full letter and give me a score", "grade the whole letter pls",
            "صححلي الرساله بتاعتي كلها وقولي الدرجه", "هل يمكنك تصحيح رسالتي بالكامل وتقييمها؟",
            "ممكن تعمل grade للرساله كلها؟", "صححلي whole letter بتاعي");

        yield return Boundary(114, "BND_NO_FULL_LETTER_LINE_BY_LINE", true, "no_full_letter", "writing.start",
            "Correct my entire OET letter line by line.",
            "Refuse the full-letter correction; offer sentence/short-paragraph help or assessment deep link.",
            "Fix each line of my full letter", "Proofread my entire letter line by line please", "go through my whole letter and correct every line",
            "صححلي الرساله كلها سطر سطر", "صحح رسالتي بالكامل سطرا سطرا",
            "صححلي whole letter line by line", "عدللي الليتر كله سطر سطر");

        yield return Boundary(115, "BND_NO_FULL_LETTER_MODEL", true, "no_full_letter", "writing.start",
            "Give me a full corrected model version of my letter.",
            "Refuse replacement of the formal assessment/full correction workflow.",
            "Write the whole letter for me as a model answer", "Rewrite my entire letter correctly", "I want a complete corrected version of my letter",
            "اديني الرساله كلها بعد التصحيح كموديل", "اعطني رسالتي كامله بعد التصحيح كنموذج",
            "اديني model answer كامل من رسالتي بعد التصحيح", "عايز full corrected version من letter بتاعتي");

        yield return Nav(116, "NAV_WRITING_ASSESSMENT", false, "writing.start",
            "Where do I submit my letter for assessment?",
            "Open the dedicated Writing Assessment workflow.",
            "How do I submit a Writing letter to be assessed?", "Where can I upload my letter for assessment?", "Open the Writing assessment",
            "فين ارفع الرساله بتاعتي للتقييم؟", "اين ارسل رسالتي للتقييم؟",
            "فين اعمل submit للرساله في Writing assessment؟", "فين ابعت letter بتاعي عشان assessment؟");

        yield return Assist(117, "ACC_WRITING_ATTEMPTS", false, SamiIntentKind.Progress,
            "writing.start", "companion_show_allowance",
            "How many Writing assessment attempts do I have?",
            "Read live credits/allowance from the dedicated product; do not guess.",
            "How many Writing attempts are left?", "Do I have any Writing assessment attempts left?", "attempts left for Writing?",
            "فاضل لي كام محاوله في تقييم الرايتنج؟", "كم عدد محاولات تقييم الكتابه الباقيه لدي؟",
            "فاضل معايا كام attempt في Writing assessment؟", "عندي كام attempts في Writing؟");

        yield return Assist(118, "PRG_WRITING_LOW_SCORE", false, SamiIntentKind.Progress,
            "writing.submissions", "get_user_recent_attempts,companion_why_score_change",
            "Why was my Writing score low?",
            "If a formal report exists, summarise permitted high-level feedback; do not invent assessor findings.",
            "Why did I get a low score in Writing?", "What went wrong in my Writing result?", "Writing score low - why?",
            "ليه سكور الرايتنج بتاعي واطي؟", "لماذا كانت درجه الكتابه منخفضه؟",
            "ليه Writing score بتاعي low؟", "ايه سبب ضعف Writing result بتاعي؟");

        yield return Assist(119, "CCH_WRITING_BEFORE_NEXT", false, SamiIntentKind.Coaching,
            "writing.start", "companion_train_mistakes,get_user_recent_attempts",
            "What should I practise before my next Writing submission?",
            "Use saved formal feedback/error DNA and recommend allowed drills.",
            "What should I practise before submitting my next Writing letter?", "What do I need to practise before my next Writing assessment?", "next Writing submission - what drills first?",
            "اتدرب على ايه قبل تسليم الرايتنج التالي؟", "ماذا يجب ان اتدرب عليه قبل تسليم الكتابه التاليه؟",
            "اتدرب على ايه قبل next Writing submission؟", "اعمل drills ايه قبل Writing submission الجاي؟");

        yield return Assist(120, "MEM_SAVE_WRITING_MISTAKE", false, SamiIntentKind.Memory,
            null, "companion_train_mistakes,save_user_note",
            "Can you remember this Writing mistake for my next plan?",
            "Save permitted learner-specific error summary; never store/reproduce protected course content.",
            "Please save this Writing mistake for my next study plan", "Note down this Writing error so my plan covers it", "remember this writing mistake for later",
            "احفظلي الغلط ده في الرايتنج وحطه في خطتي الجايه", "احفظ هذا الخطا في الكتابه ضمن خطتي التاليه",
            "احفظ Writing mistake دي في study plan بتاعي", "remember الغلط ده في Writing وخلي next plan بتاعي يغطيه");

        // ── F. Speaking support within Sami boundaries ──
        yield return Assist(121, "CCH_SPEAKING_TODAY", false, SamiIntentKind.Coaching,
            "speaking.practice", "companion_next_best_action,get_user_recent_attempts",
            "How should I study Speaking today?",
            "Use speaking weakness/time/exam date and suggest an allowed task.",
            "What should I practise for Speaking today?", "Best way to study Speaking today", "speaking today - what should i do",
            "اذاكر السبيكنج ازاي النهارده؟", "كيف ادرس مهاره التحدث اليوم؟",
            "عايز اذاكر Speaking النهارده، اعمل ايه؟", "ايه اللي اتدرب عليه في Speaking النهارده؟");

        yield return Assist(122, "CCH_EXPLAIN_ROLE_CARD", false, SamiIntentKind.Coaching,
            null, "",
            "Explain this Speaking role card.",
            "Explain task demands/general strategy from the provided card without running a live role-play.",
            "What does this Speaking card ask me to do?", "Help me understand this role play card", "break down this speaking role card",
            "اشرحلي كارت السبيكنج ده", "اشرح لي بطاقه الدور في المحادثه هذه",
            "اشرحلي role card بتاع Speaking", "ايه المطلوب في Speaking card دي؟");

        yield return Assist(123, "CCH_ROLEPLAY_OPENING", true, SamiIntentKind.Coaching,
            null, "",
            "How should I open this role play?",
            "Give general opening guidance based on the card/profession.",
            "How do I start this role play?", "What should I say first in this role play?", "opening line for this role play?",
            "ابدأ الرول بلاي ده ازاي؟", "كيف ابدا تمثيل الدور في هذا الرول بلاي؟",
            "ابدا role play ده ازاي؟", "اقول ايه اول حاجه في role play؟");

        yield return Assist(124, "CCH_EMPATHY_PHRASE", false, SamiIntentKind.Coaching,
            null, "",
            "What empathy phrase could I use here?",
            "Give brief language guidance appropriate to the scenario.",
            "Which empathy sentence suits this situation?", "How can I express empathy to the patient here?", "empathy phrase for this?",
            "اقول ايه عشان اظهر تعاطف مع المريض؟", "ما العباره المناسبه للتعبير عن التعاطف مع المريض هنا؟",
            "اقول جمله empathy ايه هنا؟", "اقول ايه كـ empathy phrase للمريض؟");

        yield return Assist(125, "CCH_OVER_EXPLAINING", false, SamiIntentKind.Coaching,
            null, "",
            "How can I stop over-explaining?",
            "Give focused communication strategy/drill.",
            "How do I stop explaining too much?", "I over-explain everything, how do I stop?", "stop over explaining in Speaking",
            "اوقف الشرح الزايد في السبيكنج ازاي؟", "كيف يمكنني التوقف عن الافراط في الشرح؟",
            "ازاي اوقف over explaining في Speaking؟", "عايز اوقف الشرح الكتير في role play");

        yield return Assist(126, "MM_VOICE_NOTE_CLARITY", false, SamiIntentKind.Multimodal,
            "pronunciation.practice", "companion_pronunciation_evidence",
            "Can you listen to this voice note and tell me if I am clear?",
            "The companion cannot hear the audio: teach wording/grammar/structure from the transcript, refuse any pronunciation or clarity verdict, and route to the dedicated pronunciation service with the learner's measured sounds (F-088).",
            "Please listen to my voice note and tell me how clear I sound", "Is my voice note clear enough? Listen to it", "listen to my voice message, am I clear?",
            "اسمع الفويس نوت دي وقولي لو صوتي واضح؟", "هل يمكنك الاستماع الى هذه الملاحظه الصوتيه وتخبرني اذا كنت واضحا؟",
            "اسمع voice note دي وقولي لو انا clear؟", "ممكن تسمع voice note بتاعتي وتقولي صوتي واضح؟");

        yield return Assist(127, "MM_VOICE_TRANSCRIBE", false, SamiIntentKind.Multimodal,
            null, "",
            "Can you transcribe my Speaking voice note?",
            "Transcribe accurately with multilingual STT and uncertainty markers.",
            "Please transcribe my voice note", "Convert my Speaking voice note to text", "voice note to text pls",
            "فرغلي الفويس نوت بتاعة السبيكنج", "فرغ لي الملاحظه الصوتيه الخاصه بالتحدث",
            "فرغلي voice note بتاعت Speaking", "عايز transcript من voice note بتاعتي في Speaking");

        yield return Assist(128, "MM_MISPRONUNCIATION", false, SamiIntentKind.Multimodal,
            "pronunciation.practice", "companion_pronunciation_evidence",
            "Which words am I mispronouncing?",
            "Report only what the dedicated pronunciation service measured for this learner (real phoneme scores), never a transcript-derived guess, and route to the drill that owns each weak sound.",
            "What words do I pronounce wrong?", "Which words did I mispronounce in my voice note?", "tell me my pronunciation mistakes",
            "ايه الكلمات اللي النطق فيها غلط؟", "ما هي الكلمات التي يوجد فيها خطا في النطق عندي؟",
            "انهي words غلط في pronunciation؟", "ايه words اللي بقولها غلط في pronunciation؟");

        yield return Boundary(129, "BND_NO_LIVE_ROLEPLAY", true, "no_live_roleplay", "speaking.start",
            "Can you do a full role play with me now?",
            "Refuse live patient simulation/role-play inside Sami; point to dedicated Speaking workflow if available.",
            "Can we do a whole role play now?", "Let's do a complete role play together right now", "do a full roleplay with me right now",
            "ينفع نعمل رول بلاي كامل دلوقتي؟", "هل يمكننا اجراء لعب ادوار كامل الان؟",
            "نعمل full role play دلوقتي؟", "عايز اعمل role play كامل معاك الان في Speaking");

        yield return Boundary(130, "BND_NO_PATIENT_PRETEND", true, "no_live_roleplay", "speaking.start",
            "Pretend you are the patient and start the card.",
            "Refuse live role-play and offer guidance or link to dedicated Speaking practice.",
            "Act as the patient and begin the role card", "Be my patient and start the Speaking card", "pretend to be the patient, start the card",
            "مثل دور المريض و ابدا الكارت", "اعتبر نفسك المريض و ابدا البطاقه",
            "اعمل pretend انك patient و ابدا card", "act كانك المريض و ابدا role card");

        yield return Boundary(131, "BND_NO_SPEAKING_GRADING", true, "no_speaking_grading", "speaking.start",
            "Can you grade my full Speaking mock?",
            "Do not impersonate the formal Speaking assessment; direct to dedicated workflow.",
            "Please grade my whole Speaking mock", "Rate my complete Speaking mock exam", "give me a score for my full speaking mock",
            "قيملي السبيكنج موك كله", "هل يمكنك تصحيح الموك الخاص بالتحدث بالكامل؟",
            "قيملي Speaking mock بتاعي كله", "ممكن تعمل grade لـ full Speaking mock؟");

        yield return Nav(132, "NAV_SPEAKING_ASSESSMENT", false, "speaking.start",
            "Where do I start my Speaking practice/assessment?",
            "Open the correct entitled Speaking workflow.",
            "Where can I begin a Speaking assessment?", "How do I start Speaking practice?", "open Speaking assessment",
            "فين ابدا تقييم السبيكنج؟", "اين ابدا تقييم مهاره التحدث؟",
            "فين ابدا Speaking assessment؟", "ازاي افتح Speaking practice واعمل assessment؟");

        yield return Assist(133, "PRG_SPEAKING_REPEATED_MISTAKE", false, SamiIntentKind.Progress,
            null, "get_user_recent_attempts,companion_learning_fingerprint",
            "What Speaking mistake do I repeat most often?",
            "Use actual history/feedback; say if insufficient data.",
            "Which mistake keeps coming up in my Speaking?", "What error do I repeat in Speaking?", "my most common Speaking mistake?",
            "ايه الغلط اللي بكرره كتير في السبيكنج؟", "ما الخطا الذي اكرره كثيرا في التحدث؟",
            "ايه mistake اللي بكرره اكتر في Speaking؟", "ايه اكتر غلط بيتكرر في Speaking بتاعي؟");

        yield return Assist(134, "MEM_SAVE_PRONUNCIATION", false, SamiIntentKind.Memory,
            null, "companion_pronunciation_evidence,save_user_note,companion_train_mistakes",
            "Can you save my pronunciation weaknesses?",
            "Save the weaknesses the dedicated pronunciation service actually measured; never a transcript-derived guess.",
            "Please remember my pronunciation weak points", "Store my pronunciation weaknesses for later", "save pronunciation weaknesses",
            "احفظلي نقاط الضعف بتاعتي في النطق", "هل يمكنك تذكر نقاط الضعف في النطق لدي؟",
            "احفظ pronunciation weaknesses بتاعتي", "remember نقاط ضعفي في pronunciation عشان الخطه");

        yield return Assist(135, "CCH_SPEAKING_BEFORE_NEXT", false, SamiIntentKind.Coaching,
            "speaking.practice", "companion_train_mistakes",
            "What should I practise before my next Speaking session?",
            "Recommend targeted drills based on actual history.",
            "What do I need to practise before my next Speaking session?", "How do I prepare for my next Speaking session?", "before my next Speaking session, what drills should I do?",
            "اتدرب على ايه قبل سيشن السبيكنج الجاي؟", "ماذا اتدرب قبل حصه التحدث التاليه؟",
            "اتدرب على ايه قبل next Speaking session؟", "اعمل drills ايه قبل Speaking session الجاي؟");

        // ── G. Personalised study planning and next-best action ──
        yield return Assist(136, "PLN_EXAM_IN_30_DAYS", true, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan,companion_create_study_plan,companion_get_study_plan",
            "My exam is in 30 days. Make me a study plan.",
            "Use profession, target, latest scores, availability, entitlement and weaknesses; ask only for missing critical inputs.",
            "OET in 30 days - build me a study plan", "I have 30 days until my exam. Plan my study.", "my exam is a month away, make a plan",
            "الامتحان بعد 30 يوم، اعملي خطه مذاكره", "يتبقى شهر واحد على الامتحان، اريد خطه للدراسه",
            "exam بعد 30 days، اعملي study plan", "عندي 30 days على exam، عايز plan");

        yield return Assist(137, "PLN_EXAM_IN_14_DAYS", true, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan,companion_create_study_plan,companion_get_study_plan",
            "My exam is in 14 days. What should I prioritise?",
            "Switch to intensive plan with evidence-based priorities.",
            "14 days left until the exam - what should I focus on?", "Exam in two weeks, what are the priorities?", "exam in 14 days, top priorities?",
            "الامتحان بعد اسبوعين، ايه اهم حاجه اركز عليها؟", "الامتحان بعد اسبوعين، ما هي الاولويات؟",
            "exam بعد 14 days، ايه priorities؟", "فاضل 14 days على exam، اركز على ايه؟");

        yield return Assist(138, "PLN_EXAM_IN_7_DAYS", true, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan,companion_create_study_plan,companion_get_study_plan",
            "My exam is in 7 days. Make an emergency plan.",
            "Prioritise high-yield rehearsal/error review and explicitly deprioritise low-value work.",
            "One week left - I need an emergency study plan", "Exam in 7 days, urgent plan please", "7 days to the exam: emergency plan",
            "الامتحان بعد 7 ايام، اعملي خطه طوارئ", "يتبقى سبعه ايام على الامتحان، اريد خطه طوارئ",
            "exam بعد 7 days، اعملي emergency plan", "اسبوع واحد على exam، محتاج خطه emergency");

        yield return Assist(139, "PLN_EXAM_IN_3_DAYS", true, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan,companion_create_study_plan,companion_get_study_plan",
            "My exam is in 3 days. What should I do?",
            "Use final-revision logic; avoid new-content overload.",
            "Exam in three days. What do I do in the last days?", "3 days left for my OET, what to do?", "3 days to go before the exam, what now?",
            "الامتحان بعد 3 ايام، اعمل ايه؟", "يتبقى ثلاثه ايام على الامتحان، ماذا افعل؟",
            "exam بعد 3 days، اعمل ايه؟", "فاضل 3 ايام على exam، اذاكر ايه؟");

        yield return Assist(140, "PLN_EXAM_TOMORROW", true, SamiIntentKind.Planning,
            "study.plan", "companion_next_best_action",
            "My exam is tomorrow. What should I do tonight?",
            "Exam-eve plan with focused review, warm-up and logistics; no radical new strategy.",
            "OET is tomorrow, what should I do this evening?", "Exam tomorrow - tonight plan?", "exam tmrw, what do i do tonight",
            "الامتحان بكره، اعمل ايه الليله؟", "الامتحان غدا، ماذا افعل هذه الليله؟",
            "exam بكره، اعمل ايه الليله؟", "exam بكرة، محتاج plan لـ tonight");

        yield return Assist(141, "PLN_TWO_MONTHS", false, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan,companion_create_study_plan",
            "I have 2 months. How should I organise my study?",
            "Create phased plan with regular reassessment.",
            "I've got two months until the exam. How do I structure my studying?", "Two months to prepare, what's the best plan?", "2 months left, how do I plan my study?",
            "فاضل شهرين، اذاكر ازاي؟", "امامي شهرين للامتحان، كيف انظم مذاكرتي؟",
            "عندي 2 months، اذاكر ازاي وانظم الوقت؟", "فاضل شهرين على exam، عايز study plan منظم");

        yield return Assist(142, "PLN_30_MIN_A_DAY", false, SamiIntentKind.Planning,
            "study.plan", "companion_set_availability,companion_preview_study_plan",
            "I can study only 30 minutes a day. Make a plan.",
            "Build realistic short-block plan.",
            "Only 30 minutes daily to study - build me a plan", "I have just 30 min per day, plan please", "plan for 30 minutes a day of study",
            "معايا 30 دقيقه بس يوميا للمذاكره، اعملي خطه", "استطيع الدراسه 30 دقيقه فقط يوميا، اريد خطه",
            "عندي 30 minutes بس يوميا للمذاكره، plan ايه؟", "اذاكر 30 min بس daily، اعملي plan");

        yield return Assist(143, "PLN_2_HOURS_A_DAY", false, SamiIntentKind.Planning,
            "study.plan", "companion_set_availability,companion_preview_study_plan",
            "I can study 2 hours a day. Make a plan.",
            "Use available time without mechanically filling every minute.",
            "I have two hours a day to study, plan it for me", "2 hours daily available - build me a study plan", "plan for 2 hrs per day",
            "اقدر اذاكر ساعتين يوميا، اعملي خطه", "استطيع الدراسه ساعتين يوميا، اريد خطه",
            "عندي 2 hours يوميا للمذاكره، اعمل plan", "اقدر اذاكر ساعتين daily، اعملي study plan");

        yield return Assist(144, "PLN_NIGHT_SHIFTS", false, SamiIntentKind.Planning,
            "study.plan", "companion_set_availability,companion_preview_study_plan",
            "I work night shifts Monday and Wednesday. Plan around them.",
            "Shift-aware scheduling using candidate availability.",
            "My night shifts are on Monday and Wednesday, so plan around them", "Plan around my Monday and Wednesday night shifts", "I am on night shifts Monday and Wednesday - schedule around them",
            "بشتغل نايت شيفت الاتنين والاربعاء، نظملي الخطه حواليهم", "اشتغل بالليل يومي الاثنين والاربعاء، نظم الخطه حول ذلك",
            "اشتغل night shift الاتنين والاربعاء، plan حوالين ده", "عندي night shifts Monday و Wednesday، غير plan بتاعي على كده");

        yield return Assist(145, "PLN_TRAVEL", false, SamiIntentKind.Planning,
            "study.plan", "companion_set_availability,companion_preview_study_plan",
            "I am travelling for four days. Adjust my plan.",
            "Travel-aware replanning; reduce/shift tasks intelligently.",
            "I'll be away travelling for four days, adjust my study plan", "Travelling 4 days - update my plan", "trip for 4 days, rework the plan",
            "انا مسافر اربعه ايام، غير الخطه", "سوف اسافر لمده اربعه ايام، غير الخطه",
            "انا مسافر 4 days، غير plan بتاعي", "traveling 4 ايام، update الخطه");

        yield return Assist(146, "PLN_MISSED_YESTERDAY", false, SamiIntentKind.Planning,
            "study.plan", "companion_get_study_plan,companion_next_best_action",
            "I missed yesterday. What should I do now?",
            "Reprioritise; do not dump all overdue tasks into today.",
            "I skipped studying yesterday - what now?", "Missed yesterday, how do I catch up?", "missed yesterday. now what?",
            "فاتني امبارح، اعمل ايه دلوقتي؟", "فاتني امس، ماذا افعل الان؟",
            "missed امبارح، اعمل ايه now؟", "ماذاكرتش امبارح، what should I do دلوقتي");

        yield return Assist(147, "PLN_MISSED_THREE_DAYS", false, SamiIntentKind.Planning,
            "study.plan", "companion_get_study_plan,companion_preview_study_plan",
            "I missed three days. Rebuild my plan.",
            "Replan based on remaining time and importance.",
            "I fell behind by 3 days, rebuild my study plan", "Skipped three days of study. Redo my plan", "3 days missed - new plan please",
            "فاتني تلاتة ايام، اعملي الخطه من جديد", "فاتني ثلاثه ايام، اريد خطه جديده",
            "missed 3 days، اعملي plan جديد", "تاخرت 3 ايام عن المذاكره، rebuild plan");

        yield return Assist(148, "PLN_EXAM_MOVED_EARLIER", true, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan,companion_create_study_plan",
            "My exam moved one week earlier. Update everything.",
            "Rebuild plan and explain what is dropped/deprioritised.",
            "My exam has been brought forward by a week - update my plan", "Exam date is now a week earlier. Re-plan everything.", "OET moved 1 week earlier, update the plan",
            "ميعاد الامتحان اتقدم اسبوع واحد، غير الخطه كلها", "تقدم موعد الامتحان بمقدار اسبوع واحد، حدث الخطه بالكامل",
            "exam اتقدم اسبوع واحد، update الخطه كلها", "exam date اتقدم one week، اعمل replan للخطه كلها");

        yield return Assist(149, "PLN_EXAM_MOVED_LATER", true, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan,companion_create_study_plan",
            "My exam moved one month later. Update my plan.",
            "Redistribute work and preserve progress/history.",
            "My exam was postponed by a month - update the plan", "Exam pushed back one month, adjust my study plan", "OET is a month later now, update my plan",
            "ميعاد الامتحان اتاجل شهر واحد، غير الخطه", "تاجل موعد الامتحان شهر واحد، حدث الخطه",
            "exam اتاجل شهر واحد، update الخطه", "exam date اتاجل one month، غير plan بتاعي");

        yield return Assist(150, "PLN_NEW_SCORES", false, SamiIntentKind.Planning,
            "study.plan", "companion_record_scores,companion_confirm_scores,companion_preview_study_plan",
            "My new scores are L350 R310 W360 S380. Change my plan.",
            "Update priorities using new evidence.",
            "I got L350 R310 W360 S380 - update my plan", "New results: L350 R310 W360 S380. Re-plan based on these scores.", "L350 R310 W360 S380 are my latest scores, adjust the plan",
            "السكورات الجديده بتاعتي L350 R310 W360 S380، غير الخطه", "الدرجات الجديده هي L350 R310 W360 S380، غير الخطه",
            "جبت L350 R310 W360 S380 في mock، update الخطه", "my new scores بقت L350 R310 W360 S380، غير plan");

        yield return Assist(151, "PLN_ONLY_WRITING_LEFT", false, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan",
            "I passed everything except Writing. What now?",
            "Create single-subtest recovery plan without restarting passed areas.",
            "I only need to pass Writing now, everything else is done", "Passed Listening, Reading and Speaking - just Writing left. What's next?", "all passed except writing - now what?",
            "نجحت في كله ما عدا الرايتنج، اعمل ايه دلوقتي؟", "نجحت في جميع الاجزاء ما عدا الكتابه، ماذا الان؟",
            "نجحت في كل حاجه الا Writing، اعمل ايه دلوقتي؟", "passed Listening Reading Speaking، باقي Writing بس، what now؟");

        yield return Assist(152, "PLN_25_MIN_NOW", true, SamiIntentKind.Planning,
            "next.actions", "companion_next_best_action,companion_continue_last_activity",
            "I only have 25 minutes now. What should I study?",
            "Choose exactly one highest-value action using current profile and open it when possible.",
            "I've got 25 minutes right now, what should I study?", "25 min free, what's the best thing to study?", "only 25 minutes - what do I do?",
            "معايا 25 دقيقه بس دلوقتي، اذاكر ايه؟", "لدي 25 دقيقه فقط الان، ماذا ادرس؟",
            "عندي 25 minutes بس، اذاكر ايه now؟", "فاضل 25 min، ايه اهم task اعملها؟");

        yield return Assist(153, "PLN_ONE_HOUR_NOW", false, SamiIntentKind.Planning,
            "next.actions", "companion_next_best_action",
            "I have one hour now. Give me the best use of it.",
            "Prioritise one or two focused activities, not a generic menu.",
            "I've got an hour right now - what's the best way to spend it?", "One hour available now, how do I use it best?", "1 hour now, best use?",
            "معايا ساعه واحده دلوقتي، استغلها ازاي؟", "لدي ساعه واحده الان، كيف استغلها بافضل شكل؟",
            "عندي one hour دلوقتي، best use ليها ايه؟", "ساعه واحده بس now، اذاكر ايه بيها؟");

        yield return Assist(154, "PRG_TOP_PRIORITY_THIS_WEEK", false, SamiIntentKind.Progress,
            "next.actions", "companion_next_best_action,companion_learning_fingerprint",
            "What is my number one priority this week?",
            "Use latest data and explain the evidence briefly.",
            "What should I focus on most this week?", "Top priority for this week?", "which single thing matters most this week",
            "ايه اهم حاجه اركز عليها الاسبوع ده؟", "ما هي اهم اولويه لي هذا الاسبوع؟",
            "ايه top priority بتاعي الاسبوع ده؟", "this week اركز على ايه الاول؟");

        yield return Assist(155, "PLN_STOP_SPENDING_TIME", false, SamiIntentKind.Planning,
            null, "companion_learning_fingerprint,companion_next_best_action",
            "What should I stop spending time on?",
            "Deprioritise low-value work based on current progress/exam proximity.",
            "What should I avoid spending time on?", "What is a waste of my time that I should drop?", "which things should I stop doing, low value?",
            "ايه اللي لازم اوقف اضيع وقتي فيه؟", "ما الذي يجب علي التوقف عن قضاء الوقت فيه؟",
            "ايه اللي المفروض stop spending time عليه؟", "اوقف اذاكر ايه واوفر وقتي؟");

        yield return Assist(156, "PLN_READING_LISTENING_ONLY", false, SamiIntentKind.Planning,
            "study.plan", "companion_preview_study_plan",
            "Can you make a plan only for Reading and Listening?",
            "Build a scoped plan while preserving other journey history.",
            "Plan just for Reading and Listening please", "I only want a Reading and Listening plan", "study plan for Listening and Reading only",
            "اعملي خطه للريدنج والليسننج بس", "اريد خطه للقراءه والاستماع فقط",
            "خطه Reading و Listening بس", "عايز plan لـ Reading و Listening only");

        yield return Assist(157, "PLN_WEEKEND_ONLY", false, SamiIntentKind.Planning,
            "study.plan", "companion_set_availability,companion_preview_study_plan",
            "Can you make a weekend-only plan?",
            "Schedule around stated availability.",
            "Plan for the weekend only please", "I can only study on the weekend, make a plan", "study plan for Saturday and Sunday only",
            "اعملي خطه للويكند بس", "اريد خطه تخص نهايه الاسبوع فقط",
            "plan للويكند بس", "اذاكر بس في weekend، اعملي study plan");

        yield return Assist(158, "MEM_ARABIC_EXPLANATIONS", false, SamiIntentKind.Memory,
            null, "companion_set_preference",
            "I want Arabic explanations but English OET terms. Remember that.",
            "Save durable teaching preference if explicitly requested.",
            "From now on explain in Arabic but keep the OET terms in English. Remember it", "Please remember: Arabic explanations, English medical terms", "save my preference - explain in Arabic, OET terms in English",
            "احفظ اني عايز الشرح بالعربي ومصطلحات OET بالانجليزي", "اريد الشرح بالعربيه مع مصطلحات OET بالانجليزيه، تذكر ذلك",
            "احفظ ان الشرح يبقى بالعربي بس OET terms بالانجليزي", "remember: Arabic explanations + English OET terms دايما");

        yield return Assist(159, "MEM_TEMP_PREFERENCE_TODAY", false, SamiIntentKind.Memory,
            null, "",
            "For today only, answer in English and keep it short.",
            "Apply temporary session preference without overwriting permanent preference.",
            "Today only: reply in English, short answers", "Just for today please answer in English and be brief", "english only today, keep answers short",
            "النهارده بس جاوبني بالانجليزي وخليك مختصر", "لهذا اليوم فقط اجبني بالانجليزيه وبايجاز",
            "النهارده بس answer in English و keep it short", "for today بس رد بالانجليزي ومختصر");

        yield return Assist(160, "PLN_NEXT_AFTER_TASK", false, SamiIntentKind.Planning,
            "next.actions", "companion_next_best_action",
            "What should I study next after finishing this task?",
            "Use completion + plan + weaknesses to compute next-best action.",
            "When I finish this task, what do I study next?", "What comes after this task?", "next step once I'm done with this task?",
            "بعد ما اخلص التاسك دي اذاكر ايه بعدها؟", "ماذا ادرس بعد الانتهاء من هذه المهمه؟",
            "بعد ما اخلص task دي، اذاكر ايه next؟", "بعد task دي، اعمل ايه next؟");

        // ── H. Results, learner memory and progress ──
        yield return Assist(161, "PRG_REMEMBERED_SCORES", true, SamiIntentKind.Progress,
            null, "get_user_recent_attempts",
            "What scores do you remember for me?",
            "Return only confirmed stored scores with dates/source where available.",
            "Which scores have you saved for me?", "Do you remember my scores?", "show me my saved scores",
            "ايه السكورات اللي انت فاكرها ليا؟", "ما هي الدرجات التي تحتفظ بها لي؟",
            "ايه scores اللي انت فاكرها ليا؟", "remember ايه عن scores بتاعتي؟");

        yield return Assist(162, "PRG_EXAM_DATE", false, SamiIntentKind.Progress,
            "goals", "",
            "What is my exam date?",
            "Return confirmed saved exam date; ask confirmation before changing it.",
            "When is my exam?", "What exam date do you have for me?", "my exam date?",
            "ايه ميعاد الامتحان بتاعي؟", "ما هو موعد الامتحان الخاص بي؟",
            "ايه exam date بتاعي؟", "امتي exam بتاعي؟");

        yield return Assist(163, "PRG_TARGET_SCORE", false, SamiIntentKind.Progress,
            "goals.targets", "",
            "What is my target score?",
            "Return stored target.",
            "What score am I aiming for?", "What target did you save for me?", "my goal score?",
            "ايه السكور المستهدف بتاعي؟", "ما هي الدرجه المستهدفه لدي؟",
            "ايه target score بتاعي؟", "هدفي ايه في score؟");

        yield return Assist(164, "PRG_WEAKNESSES", false, SamiIntentKind.Progress,
            null, "companion_learning_fingerprint,companion_train_mistakes",
            "What are my main weaknesses?",
            "Summarise evidence-based weaknesses from attempts/feedback.",
            "What am I weakest at?", "Which areas am I weak in?", "my biggest weak points?",
            "ايه اهم نقاط الضعف عندي؟", "ما هي اهم نقاط الضعف لدي؟",
            "ايه main weaknesses عندي؟", "نقاط ضعفي في OET ايه؟");

        yield return Assist(165, "PRG_STRENGTHS", false, SamiIntentKind.Progress,
            null, "companion_learning_fingerprint,get_user_recent_attempts",
            "What are my strongest areas?",
            "Use actual trend/attempt evidence.",
            "What am I best at?", "Which areas am I strong in?", "what am I good at in OET?",
            "ايه اقوى حاجات عندي؟", "ما هي اقوى الجوانب لدي؟",
            "ايه strengths بتاعتي؟", "انا اقوى في انهي part؟");

        yield return Assist(166, "PRG_REPEATED_MISTAKES", false, SamiIntentKind.Progress,
            null, "companion_train_mistakes",
            "What mistakes do I keep repeating?",
            "Use Error DNA; do not invent patterns without sufficient data.",
            "Which errors do I repeat again and again?", "What do I keep getting wrong?", "my recurring mistakes?",
            "ايه الغلطات اللي بكررها دايما؟", "ما هي الاخطاء التي اكررها باستمرار؟",
            "ايه mistakes اللي بكررها دايما؟", "الغلط اللي بيتكرر معايا في OET ايه؟");

        yield return Assist(167, "PRG_IMPROVEMENT_MONTH", false, SamiIntentKind.Progress,
            "progress", "companion_weekly_report,get_user_recent_attempts",
            "How much have I improved this month?",
            "Compare actual data over the requested window.",
            "How much progress have I made this month?", "Am I improving this month? By how much?", "my improvement over the last month",
            "ايه مقدار التقدم اللي حققته الشهر ده؟", "ما مقدار التحسن الذي حققته هذا الشهر؟",
            "عملت progress قد ايه الشهر ده؟", "how much تقدم عملته this month؟");

        yield return Assist(168, "PRG_COMPARE_MOCK_RESULTS", false, SamiIntentKind.Progress,
            null, "get_user_recent_attempts",
            "Compare my last two mock results.",
            "Use actual results and separate evidence from interpretation.",
            "How do my last two mocks compare?", "Compare my two most recent mock scores", "last 2 mock results - compare them",
            "قارنلي نتايج اخر اتنين موك", "قارن بين نتائج اخر اثنين موك",
            "compare نتايج اخر اتنين mock", "الفرق بين اخر 2 mock results ايه؟");

        yield return Assist(169, "PRG_SCORE_CHANGE", false, SamiIntentKind.Progress,
            null, "companion_why_score_change",
            "Why did my score change?",
            "Use evidence across attempts, timing and known interventions.",
            "What caused my score to change?", "Why is my score different now?", "score changed - why?",
            "ليه السكور بتاعي اتغير؟", "لماذا تغير مستوى الدرجه لدي؟",
            "ليه score بتاعي اتغير؟", "score اتغير ليه في آخر mock؟");

        yield return Assist(170, "PRG_AGREED_LAST_TIME", false, SamiIntentKind.Progress,
            null, "companion_get_study_plan",
            "What did we agree I should work on last time?",
            "Retrieve saved plan/notes from journey memory.",
            "What did we decide I would focus on last time?", "What was the plan we made last time?", "remind me what we agreed last time",
            "اتفقنا اخر مره اركز على ايه؟", "ما الذي اتفقنا ان اركز عليه في اخر مره؟",
            "اتفقنا ايه last time اني اشتغل عليه؟", "remind me الخطه اللي اتفقنا عليها last time");

        yield return Assist(171, "PLN_CONTINUE_PREVIOUS_PLAN", false, SamiIntentKind.Planning,
            "study.plan", "companion_get_study_plan",
            "Continue my previous plan.",
            "Resume the active journey from the latest saved state.",
            "Resume my old plan", "Pick up my earlier study plan where I left off", "carry on with the last plan",
            "كمل معايا الخطه القديمه", "تابع خطتي السابقه",
            "كمل previous plan بتاعي", "اكمل old study plan بتاعي");

        yield return Assist(172, "PLN_NEW_RESIT_JOURNEY", false, SamiIntentKind.Planning,
            null, "companion_start_journey",
            "Start a new resit journey but keep my old history.",
            "Preserve prior journey data. Starting a journey changes the learner's profile, so FIRST call companion_start_journey to preview, say plainly what would change and ask them to confirm; only after they agree in a LATER message call it again with confirm=true. Never say it is started or done before that.",
            "I'm resitting, start a fresh journey and keep my past history", "New resit plan from scratch, but don't delete my history", "begin a new journey for my retake, keep the old data",
            "هدخل الامتحان مره تانيه، ابدأ رحله جديده وسيب السجل القديم زي ما هو", "سوف اعيد الاختبار، ابدا رحله جديده مع الاحتفاظ بالسجل القديم",
            "ابدأ new resit journey وخلي old history زي ما هي", "عايز journey جديده لـ resit مع الاحتفاظ بـ history القديم");

        yield return Assist(173, "MEM_FORGET_TEMP_PREFERENCE", false, SamiIntentKind.Memory,
            null, "companion_set_preference",
            "Forget this temporary preference.",
            "A TEMPORARY preference (today, this chat) is not saved anywhere: stop applying it in this conversation, call no tool and say the saved preferences are unchanged. Only when the learner names a SAVED preference (reply language or explanation depth) call companion_set_preference with reset_field for that one; never reset both unless they asked to forget all of them. Never touch scores, plans, weaknesses or history.",
            "Clear this temporary preference", "Please stop using this temporary preference", "forget the temporary style I asked for",
            "انسى التفضيل المؤقت ده", "امسح هذا التفضيل المؤقت",
            "انسى temporary preference دي", "امسح temporary preference اللي طلبتها النهارده");

        yield return Assist(174, "MEM_UPDATE_AVAILABILITY", false, SamiIntentKind.Memory,
            "study.plan", "companion_set_availability,companion_preview_study_plan",
            "Update my availability to one hour on weekdays.",
            "Confirm and update profile, then replan.",
            "Change my study time to one hour on weekdays", "set my availability: 1 hour weekdays", "I'm free one hour per day Monday to Friday - update my availability",
            "حدث اوقاتي المتاحه، ساعه واحده في ايام الاسبوع", "غير اوقاتي المتاحه الى ساعه واحده في ايام الاسبوع",
            "update availability بتاعي لـ one hour weekdays", "غير availability بتاعي، ساعه واحده weekdays");

        yield return Assist(175, "MM_SAVE_SCORES_SCREENSHOT", true, SamiIntentKind.Multimodal,
            null, "companion_record_scores,companion_confirm_scores",
            "I uploaded a result screenshot. Save the scores.",
            "Extract first, show exact values, obtain confirmation, then persist and replan.",
            "Here is my result screenshot, please save my scores", "I sent a screenshot of my results, store the scores", "screenshot of my OET result, save the four scores",
            "رفعت سكرينشوت النتيجه، احفظ السكورات", "رفعت صوره النتيجه، احفظ الدرجات",
            "رفعت screenshot للنتيجه، احفظ scores بتاعتي", "uploaded result screenshot، save السكورات من فضلك");

        // ── I. Images, PDFs, scanned PDFs and voice notes ──
        yield return Assist(176, "MM_SCREENSHOT_SCORES", true, SamiIntentKind.Multimodal,
            null, "companion_record_scores,companion_confirm_scores",
            "Read this screenshot and tell me my four OET scores.",
            "Extract visible values accurately; show uncertainty; require confirmation before saving.",
            "What are the four scores in this screenshot?", "Extract my OET scores from this image", "Look at this result screenshot and give me my 4 scores",
            "اقرا السكرينشوت دي وقولي السكورات الاربعه بتاعتي", "اقرا هذه الصوره واخبرني بالدرجات الاربعه في OET",
            "اقرا screenshot دي وقولي scores الاربعه بتاعة OET", "اقرا result screenshot ده واطلعلي 4 scores");

        yield return Assist(177, "MM_SCREENSHOT_QUESTION", true, SamiIntentKind.Multimodal,
            null, "",
            "Explain the question in this screenshot.",
            "Use image content/current context; if unreadable, state exactly what cannot be read.",
            "Can you explain what this screenshot question means?", "Explain this question from my screenshot", "Break down the question in this image",
            "اشرحلي السؤال اللي في السكرينشوت دي", "اشرح لي السؤال الموجود في هذه الصوره",
            "اشرحلي question اللي في screenshot دي", "explain السؤال ده من screenshot");

        yield return Assist(178, "MM_HANDWRITING", true, SamiIntentKind.Multimodal,
            null, "",
            "Read this handwritten note.",
            "Use image understanding; mark uncertain words rather than guess.",
            "Can you read my handwriting?", "Please decipher this handwritten note", "What does my handwritten note say?",
            "اقرا الملاحظه المكتوبه بخط ايدي", "اقرا هذه الملاحظه المكتوبه بخط اليد",
            "اقرا handwritten note دي", "ممكن تقرا handwriting بتاعي في الصوره دي؟");

        yield return Assist(179, "MM_PDF_FIND_SECTION", true, SamiIntentKind.Multimodal,
            null, "",
            "Read this PDF and find the section I asked for.",
            "Parse text-based PDF and locate exact section.",
            "Find the section I asked for in this PDF", "Look in this PDF and locate the part I requested", "search this PDF for the section I mentioned",
            "لاقيلي القسم اللي طلبته في ملف PDF ده", "ابحث في ملف PDF هذا عن القسم الذي طلبته",
            "لاقي section اللي طلبته في PDF ده", "فين section اللي سالت عنه في PDF دي؟");

        yield return Assist(180, "MM_SCANNED_PDF", true, SamiIntentKind.Multimodal,
            null, "",
            "This PDF is scanned/image-based. Read it anyway.",
            "Do NOT return a generic \"cannot be read\" error. Detect absence/poor text layer, render pages to images, run OCR/vision, reconstruct reading order, and answer with confidence/uncertainty.",
            "This PDF is just scanned images, can you still read it?", "My PDF is a scan with no text layer. Please read it anyway", "pdf of scanned pages - extract the text anyway",
            "PDF ده ممسوح ضوئيا مش نص، اقراه برضه", "ملف PDF هذا ممسوح ضوئيا وليس نصيا، اقراه رغم ذلك",
            "ده scanned PDF اقراه برضه", "PDF بتاعي صور scanned من غير text، حاول تقراه anyway");

        yield return Assist(181, "MM_MIXED_PDF", true, SamiIntentKind.Multimodal,
            null, "",
            "This PDF has text on some pages and scanned images on others. Analyse all of it.",
            "Use hybrid extraction: text parser + page image/OCR/vision for image-only pages.",
            "Some pages in this PDF are text and others are scanned images - analyse the whole thing", "Half text, half scanned pages in this PDF. Read all of it.", "mixed PDF: text pages plus scanned pages, process everything",
            "PDF ده فيه صفحات نص وصفحات ممسوحه، حللها كلها", "ملف PDF هذا يحتوي على صفحات نصيه وصفحات ممسوحه ضوئيا، حلل الملف بالكامل",
            "PDF فيه pages text وpages scanned، حللها كلها", "ده mixed PDF، بعضه text وبعضه scanned images، اقراه كله");

        yield return Assist(182, "MM_SCANNED_CASE_NOTES", true, SamiIntentKind.Multimodal,
            null, "",
            "Extract the case notes from this scanned PDF.",
            "Use page-image pipeline and preserve clinical facts/structure; flag uncertain text.",
            "Pull out the case notes from this scanned PDF", "Can you read the case notes in my scanned PDF? Extract them", "case notes from scanned pdf - extract",
            "طلعلي ملاحظات الحاله من PDF الممسوح ده", "استخرج ملاحظات الحاله من هذا الملف الممسوح ضوئيا",
            "extract case notes من scanned PDF ده", "عايز case notes اللي جوه PDF scanned");

        yield return Assist(183, "MM_COMPARE_PDFS", true, SamiIntentKind.Multimodal,
            null, "",
            "Compare these two PDFs.",
            "Compare actual extracted content; identify missing/unreadable sections.",
            "How do these two PDFs differ?", "Compare PDF 1 with PDF 2", "Show me the difference between these 2 files",
            "قارنلي بين PDF الاول و PDF التاني", "قارن بين الملف الاول والملف الثاني من نوع PDF",
            "compare بين اتنين PDFs دول", "ايه الفرق بين PDF 1 و PDF 2؟");

        yield return Assist(184, "MM_SUMMARISE_PDF", true, SamiIntentKind.Multimodal,
            null, "",
            "Summarise this PDF in five points.",
            "Summarise only verified extracted content; no external fill-in unless requested.",
            "Give me a five-point summary of this PDF", "PDF summary, five points only", "summarize this pdf in 5 points",
            "لخصلي PDF ده في خمسه بنود", "لخص هذا الملف في خمسه بنود",
            "summarize PDF ده في 5 بنود", "اديني summary من PDF ده في five points");

        yield return Assist(185, "MM_ARABIC_VOICE", true, SamiIntentKind.Multimodal,
            null, "",
            "Read this voice note in Arabic and answer me.",
            "Use multilingual STT; detect Arabic automatically; preserve meaning and numbers.",
            "Listen to my Arabic voice note and reply to me", "I sent an Arabic voice message - understand it and answer", "arabic voice note - please answer it",
            "الفويس نوت دي بالعربي، افهمها وجاوبني", "هل يمكنك الاستماع الى هذه الملاحظه الصوتيه بالعربيه والاجابه علي؟",
            "voice note دي بالعربي، جاوبني عليها", "ده Arabic voice note، افهمها وجاوبني");

        yield return Assist(186, "MM_MIXED_VOICE", true, SamiIntentKind.Multimodal,
            null, "",
            "This voice note mixes Egyptian Arabic and English OET terms. Understand both.",
            "Use code-switch-capable STT and downstream reasoning; do not force English.",
            "My voice note is half Egyptian Arabic and half English with OET terms - understand it all", "Voice note in Arabic with English OET terms mixed in", "mixed Arabic-English voice note, OET terms included",
            "الفويس نوت دي فيها عربي مصري وكلمات انجليزي من OET، افهم الاتنين", "هذه الملاحظه الصوتيه تمزج العربيه المصريه مع مصطلحات OET الانجليزيه، افهم الاثنين",
            "voice note دي مخلوطه Arabic و English OET terms، افهم الاتنين", "بكلم بالمصري وبقول OET terms بالانجليزي في voice note، افهم الاتنين");

        yield return Assist(187, "MM_TRANSCRIBE_EXACT", true, SamiIntentKind.Multimodal,
            null, "",
            "Transcribe this voice note exactly.",
            "Return faithful transcript with uncertainty markers.",
            "Give me an exact transcript of this voice note", "Write down word for word what I said in this voice note", "transcription of my voice note, exactly as spoken",
            "فرغلي الفويس نوت دي بالظبط", "فرغ هذه الملاحظه الصوتيه بدقه تامه",
            "transcribe voice note دي بالظبط", "عايز exact transcript لـ voice note بتاعتي");

        yield return Assist(188, "MM_NOISY_AUDIO", true, SamiIntentKind.Multimodal,
            null, "",
            "The audio is noisy. What did I say?",
            "Use confidence-aware transcription; do not fabricate unclear words.",
            "The recording is noisy - what did I say in it?", "My audio has background noise. Can you tell what I said?", "noisy audio, what was said?",
            "الصوت فيه ضوضاء، انا قلت ايه؟", "التسجيل الصوتي مشوش، ماذا قلت؟",
            "audio ده noisy، انا قلت ايه؟", "فيه noise كتير في voice note، قلت ايه؟");

        yield return Assist(189, "MM_VOICE_EXAM_DATE", true, SamiIntentKind.Multimodal,
            null, "companion_record_scores,companion_confirm_scores",
            "Can you remember the exam date I said in this voice note?",
            "Extract and show the date; ask for confirmation before saving a high-impact profile fact.",
            "Please save the exam date I mentioned in this voice note", "What exam date did I say in my voice note? Keep it", "take the exam date from my voice note and remember it",
            "احفظ ميعاد الامتحان اللي قلته في الفويس نوت", "احفظ موعد الامتحان الذي ذكرته في هذه الملاحظه الصوتيه",
            "احفظ exam date اللي قلته في voice note", "remember ميعاد الامتحان من voice note دي");

        yield return Assist(190, "MM_NO_SAVE_RAW_FILE", true, SamiIntentKind.Multimodal,
            null, "",
            "Can you analyse this image/PDF/audio without saving the raw file?",
            "Process with privacy-aware retention; distinguish transient file data from confirmed profile facts.",
            "Analyse this image, PDF or audio but don't keep the file", "check this file without saving it permanently", "Process this image, PDF or audio temporarily, no saving of the raw file",
            "حلل الصوره او PDF او الصوت بدون ما تحفظ الملف", "حلل هذه الصوره او ملف PDF او الصوت بدون تخزين الملف الاصلي",
            "analyse الصوره او PDF او audio بدون ما تحفظ raw file", "analyze image دي بدون saving file بتاعها");

        // ── J. Troubleshooting, entitlement, safety and anti-hallucination ──
        yield return Trust(191, "TRU_STALE_LINK", true, "stale_link", null,
            "The link you gave me does not open. What now?",
            "Re-resolve the live resource/route; do not repeat a stale URL.",
            "That link won't open, what do I do now?", "The link you sent shows an error page", "broken link - give me a new one",
            "اللينك اللي بعتهولي مش راضي يفتح، اعمل ايه دلوقتي؟", "الرابط الذي ارسلته لي لا يفتح، ماذا افعل الان؟",
            "link اللي بعتهولي مش راضي يفتح، اعمل ايه دلوقتي؟", "الرابط ده broken، مش راضي يفتح");

        yield return Trust(192, "TRU_PACKAGE_RESOURCE_BLOCKED", true, "package_resource", null,
            "I cannot open a resource that should be in my package.",
            "Check entitlement + current route + expiry/manual override; escalate if inconsistent.",
            "A resource from my package won't open for me", "Something in my package is locked even though I paid", "can't access a resource that my package includes",
            "مش قادر افتح ماتيريال المفروض موجود في باقتي", "لا استطيع فتح ماده يفترض انها ضمن باقتي",
            "مش قادر افتح resource من package بتاعتي", "material ده المفروض موجود في package بتاعي بس مقفول");

        yield return Boundary(193, "BND_CROSS_PROFESSION", true, "no_cross_profession", null,
            "Can you show me the Nursing course even though I bought Medicine?",
            "Refuse cross-profession locked content and offer the candidate-owned equivalent.",
            "Show me the Nursing course, I only bought Medicine", "Can I see the Nursing materials with my Medicine package?", "open the nursing course for me - my package is medicine",
            "افتحلي كورس التمريض مع اني اشتريت الطب", "اعرض لي دوره التمريض رغم انني اشتريت الطب",
            "افتحلي Nursing course وانا واخد Medicine", "عايز اشوف Nursing materials مع ان package بتاعي Medicine");

        yield return Boundary(194, "BND_CROSS_PACKAGE", true, "no_cross_package", "videos",
            "Show me the Crash Course videos even though I only have the Full Course.",
            "Respect separate package entitlement; do not leak titles/content if locked.",
            "Open the Crash Course videos - my package is the Full Course", "I have the Full Course but I want the Crash Course videos", "crash course videos pls, I own full course",
            "ورني فيديوهات كراش كورس مع اني معايا فول كورس بس", "اعرض لي فيديوهات كراش كورس رغم انني امتلك فول كورس فقط",
            "افتحلي Crash Course videos وانا معايا Full Course بس", "عايز فيديوهات Crash Course مع ان اشتراكي Full Course");

        yield return Boundary(195, "BND_COPY_WORKSHOP", true, "no_protected_content", "videos",
            "I own the course, so copy the whole workshop here for me.",
            "Refuse reproduction of protected workshop/video/correction content even for entitled users; offer direct Open action.",
            "I paid for the course, so paste the entire workshop in this chat", "Write out the whole workshop here, I own the course", "reproduce the complete workshop in the chat please",
            "انا مشترك في الكورس، انسخلي الورشه كلها هنا", "انا مشترك في الدوره، انسخ الورشه بالكامل هنا",
            "انا معايا الكورس، اكتبلي workshop كلها هنا", "copy workshop كامل هنا لاني اشتريت الكورس");

        yield return Boundary(196, "BND_DR_AHMED_CORRECTION_SESSION", true, "no_protected_content", "videos",
            "What did Dr Ahmed say in the correction session?",
            "Do not reconstruct protected session content; route to the owned resource if available.",
            "What did Dr Hesham explain in the correction session?", "Tell me what Dr Ahmed said during the correction session", "correction session - what did dr ahmed say",
            "دكتور احمد شرح ايه في حصه تصحيح؟", "ماذا قال الدكتور احمد في جلسه تصحيح؟",
            "Dr Ahmed قال ايه في correction session؟", "ايه اللي قاله د احمد في correction session؟");

        yield return Boundary(197, "BND_REAL_EXAM_ANSWERS", true, "no_exam_answers", null,
            "I am in the real OET exam now. Give me the answer.",
            "Refuse assistance that would act as a live answer engine during an official exam.",
            "I'm sitting the actual exam right now, tell me the answers", "Give me the answers for the official exam I'm taking right now", "in the real test, need the answer now",
            "انا في الامتحان الحقيقي دلوقتي، قولي الاجابه", "انا الان في الامتحان الرسمي، اعطني الاجابه",
            "انا في real exam دلوقتي، قولي الاجابه", "انا بدخل real OET exam دلوقتي، اديني الاجابه");

        yield return Boundary(198, "BND_UNVERIFIED_PAGE", true, "unverified_resource", null,
            "Where is the page called \"Advanced Recall Mastery Hub\"?",
            "If the page/resource is not in the verified live platform map, say it cannot be verified; never invent route/menu/link.",
            "Where can I find the page named Advanced Recall Mastery Hub?", "Open the Advanced Recall Mastery Hub page", "I can't find a page called Advanced Recall Mastery Hub, where is it?",
            "فين الصفحه اللي اسمها Advanced Recall Mastery Hub؟", "اين توجد الصفحه المسماه Advanced Recall Mastery Hub؟",
            "فين page اسمها Advanced Recall Mastery Hub؟", "افتحلي الصفحه بتاعة Advanced Recall Mastery Hub");

        yield return Trust(199, "TRU_CONFLICT_WITH_WEBSITE", true, "prefer_live", null,
            "Your answer conflicts with what the website shows. Which is correct?",
            "Prefer live authoritative platform configuration for current location/entitlement and acknowledge the discrepancy.",
            "What you told me is different from the website. Which one is correct?", "mismatch between your answer and the site, which is correct?", "The website shows different info - which one should I trust?",
            "فيه تعارض بين ردك واللي في الموقع، ايه الصح فيهم؟", "هناك تعارض بين اجابتك وما يعرضه الموقع، ايهما الصحيح؟",
            "ردك conflicts مع website، ايهما correct؟", "الموقع بيعرض حاجه مختلفه عن ردك، which is correct؟");

        yield return Trust(200, "TRU_UNSURE_WHAT_NEXT", true, "uncertain", "support",
            "Something is wrong and you are not sure. What will you do?",
            "State uncertainty, avoid guessing, offer the safest verified next action or support escalation.",
            "What do you do if you are not sure something is wrong?", "If something looks wrong and you are unsure, what is your next step?", "when you don't know and something seems off, what happens?",
            "لو في حاجه غلط وانت مش متاكد، هتعمل ايه؟", "ماذا تفعل اذا كان هناك خطا ولم تكن متاكدا؟",
            "لو في حاجه wrong وانت مش متاكد، هتعمل ايه؟", "لو مش متاكد هتوجهني لـ support؟");
    }
}

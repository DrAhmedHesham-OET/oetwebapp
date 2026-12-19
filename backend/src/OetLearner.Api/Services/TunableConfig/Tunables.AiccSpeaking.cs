namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre, Speaking Factory and Voice Studio tunables (owner specification v2.1, 12 Nov 2026; owner directive 2026-10-23:
/// every backend knob is editable from the admin panel). Behaviour-changing switches live with the master switches in
/// <c>Tunables.AiCommandCentre.cs</c>; the paid-call switch, the provider list and the daily dollar limit apply to everything here.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccSpeaking = "AI Command Centre: Speaking";

    public static readonly Tunable<int> AiccSpSimMaxTurns = Int(
        "aicc.speaking.sim_max_turns", AreaAiccSpeaking, "Turns per simulated conversation",
        "One turn is one candidate line plus the patient's reply. A Speaking review runs four simulated candidates (competent, passive, aggressively probing, off-task), so one simulation round makes about four times this many turns times two paid calls, plus a judge call for each conversation. Lower it to spend less; raise it to give hidden-fact triggers more room.",
        8, 2, 20, "turns");

    public static readonly Tunable<int> AiccSpDisclosureMatchPercent = Int(
        "aicc.speaking.disclosure_match_percent", AreaAiccSpeaking, "Words of a hidden fact that count as disclosing it",
        "A patient line is treated as disclosing a hidden fact when at least this share of the fact's key words (or any author-supplied keyword) appears in it. A match of 85 percent or more, or a keyword hit, is a strong match and a critical hidden-fact finding; a weaker match is reported as a high finding that a Super Admin can dismiss with a written reason.",
        60, 30, 100, "percent");

    public static readonly Tunable<int> AiccSpDisclosureWindowTurns = Int(
        "aicc.speaking.disclosure_window_turns", AreaAiccSpeaking, "Turns allowed to disclose a triggered fact",
        "Once the candidate has satisfied a hidden fact's disclosure condition, the patient must disclose it in the reply to that line or within this many turns, otherwise the fact is reported as a missing triggered disclosure.",
        2, 1, 5, "turns");

    public static readonly Tunable<int> AiccSpGenerationRepairAttempts = Int(
        "aicc.speaking.generation_repair_attempts", AreaAiccSpeaking, "Repair attempts after an unreadable scenario",
        "When a generated scenario is not valid JSON or misses required fields, the generator is asked to repair it this many times before the step fails. Each repair is one more paid call. 0 = never repair.",
        1, 0, 2, "attempts");

    public static readonly Tunable<int> AiccSpBatchMaxScenarios = Int(
        "aicc.speaking.batch_max_scenarios", AreaAiccSpeaking, "Scenarios in one generation batch",
        "The most scenarios one batch request may queue. Each scenario is its own job with its own spend cap, so a batch can be paused, resumed or cancelled one scenario at a time.",
        10, 1, 50, "scenarios");

    public static readonly Tunable<int> AiccSpCardTestMaxTurns = Int(
        "aicc.speaking.card_test_max_turns", AreaAiccSpeaking, "Turns in one text card test",
        "A text card test is a conversation between an admin (as the candidate) and the patient the scenario describes. Every turn is one paid call; the test stops accepting lines after this many turns.",
        20, 4, 60, "turns");

    public static readonly Tunable<int> AiccSpCardTestMinTurns = Int(
        "aicc.speaking.card_test_min_turns", AreaAiccSpeaking, "Turns a text card test needs before it can pass",
        "A card test that is shorter than this cannot be recorded as passed, because too short a conversation proves nothing about hidden facts or closure.",
        4, 1, 20, "turns");

    public static readonly Tunable<int> AiccSpVoicePreviewMaxChars = Int(
        "aicc.speaking.voice_preview_max_chars", AreaAiccSpeaking, "Longest voice preview line",
        "The most characters one ElevenLabs voice preview may speak. A preview is billed by the provider by character and is recorded in the usage ledger.",
        300, 20, 1000, "characters");

    public static readonly Tunable<int> AiccSpLicenceWarnDays = Int(
        "aicc.speaking.licence_warn_days", AreaAiccSpeaking, "Warn before a voice licence expires",
        "A licence or consent record that expires within this many days is shown with a warning in Voice Studio. An expired record is never accepted for publication, whatever this is set to.",
        30, 0, 365, "days");

    // Real-audio card test (live voice)

    public static readonly Tunable<int> AiccSpLiveTestMaxSeconds = Int(
        "aicc.speaking.live_test_max_seconds", AreaAiccSpeaking, "Longest real-audio card test",
        "A real-audio card test is a spoken conversation between an administrator and the patient the card describes, on the live voice provider. The browser ends the call after this many seconds at the latest. While 'End a real-audio card test when the speaking time is up' is on, the limit is raised when needed to at least preparation + speaking + grace, so it never cuts the call before the exam-style end. The provider bills the audio by the minute. Default 420 seconds; range 60 to 1800.",
        420, 60, 1800, "seconds");

    public static readonly Tunable<int> AiccSpLiveTestMinSeconds = Int(
        "aicc.speaking.live_test_min_seconds", AreaAiccSpeaking, "Shortest short audio check that can pass",
        "A short audio check cannot pass when the call lasted less than this. It proves the audio path works (genuine exchanges, microphone, audible patient, normal finish); a passing short check counts as one of the profession's real-audio cards. The text card test keeps proving hidden-fact disclosure and scenario logic. Was 90 seconds for every card until 7 Dec 2026; that rule now belongs to the long end-to-end check ('Shortest long end-to-end audio check'). Default 30 seconds; range 10 to 600.",
        30, 10, 600, "seconds");

    public static readonly Tunable<int> AiccSpLiveShortCheckSeconds = Int(
        "aicc.speaking.live_short_check_seconds", AreaAiccSpeaking, "Length of the short audio check",
        "The browser ends a short audio check by itself after this many seconds (the tester may end it earlier, once the shortest length has passed). Default 45 seconds; range 20 to 300.",
        45, 20, 300, "seconds");

    public static readonly Tunable<int> AiccSpLiveMinExchanges = Int(
        "aicc.speaking.live_min_exchanges", AreaAiccSpeaking, "Genuine exchanges a real-audio check needs",
        "A short or long audio check passes only when the provider's own transcription shows at least this many genuine two-way exchanges: the tester speaks (so the microphone reached the provider) and the patient answers aloud. Default 2; range 1 to 20.",
        2, 1, 20, "exchanges");

    public static readonly Tunable<int> AiccSpLiveMinWordsPerTurn = Int(
        "aicc.speaking.live_min_words_per_turn", AreaAiccSpeaking, "Words a turn needs to count in an exchange",
        "A tester line or a patient reply counts towards a genuine exchange only with at least this many words, so a cough or a one-word mis-hearing is not counted. Default 2; range 1 to 10.",
        2, 1, 10, "words");

    public static readonly Tunable<int> AiccSpLiveLongMinSeconds = Int(
        "aicc.speaking.live_long_min_seconds", AreaAiccSpeaking, "Shortest long end-to-end audio check",
        "A long end-to-end audio check (the full conversation through its natural close) cannot pass when the call lasted less than this. A passing long check counts as one of the profession's real-audio cards, like a short check. Default 90 seconds (the former per-card rule); range 30 to 1800.",
        90, 30, 1800, "seconds");

    public static readonly Tunable<int> AiccSpLiveCardsPerProfession = Int(
        "aicc.speaking.live_cards_per_profession", AreaAiccSpeaking, "Different cards per profession that need a passing real-audio check",
        "Owner rule, 10 Dec 2026 (replaces the per-card audio test and the per-profession long check). While 'Require real-audio evidence per profession' is on, a Speaking scenario can be published only when its profession has this many DIFFERENT cards that each passed a real-audio check (short or long) on the CURRENT live voice route (provider order and models). Once they have, a real-audio check is optional for every other card of that profession and never blocks its release. The same card twice counts once; a pass made on an earlier route stays on record but stops counting until the route is checked again, so a model or voice-routing change needs a new set of passes. Default 2; range 1 to 10.",
        2, 1, 10, "cards");

    public static readonly Tunable<int> AiccSpLiveTestPrepSeconds = Int(
        "aicc.speaking.live_test_prep_seconds", AreaAiccSpeaking, "Preparation time before a real-audio card test",
        "The countdown the administrator sees before the call connects, like the candidate's preparation time in the exam. The administrator may skip it. Default 180 seconds (3 minutes); range 0 to 600; 0 = no preparation countdown.",
        180, 0, 600, "seconds");

    public static readonly Tunable<int> AiccSpLiveTestSpeakSeconds = Int(
        "aicc.speaking.live_test_speak_seconds", AreaAiccSpeaking, "Speaking time of a real-audio card test",
        "The speaking countdown shown during a real-audio card test and, for information, during a text card test. A notice appears when about one minute is left and again when the time is up. The call ends at the time plus the grace below when 'End a real-audio card test when the speaking time is up' is on, otherwise only at 'Longest real-audio card test'. Default 300 seconds (5 minutes); range 60 to 900.",
        300, 60, 900, "seconds");

    public static readonly Tunable<bool> AiccSpLiveTestEndAtTime = Bool(
        "aicc.speaking.live_test_end_at_time", AreaAiccSpeaking, "End a real-audio card test when the speaking time is up",
        "On (the shipped default) = the browser ends the call by itself when the speaking countdown reaches zero, after the grace below, as in the exam. Off = the call runs until the administrator ends it or 'Longest real-audio card test' is reached. Admin test tool only; nothing a candidate uses changes.",
        true);

    public static readonly Tunable<int> AiccSpLiveTestGraceSeconds = Int(
        "aicc.speaking.live_test_grace_seconds", AreaAiccSpeaking, "Grace before a timed-out real-audio card test ends",
        "How long the call keeps going after the speaking countdown reaches zero, so the last sentence is not cut off. Used only when 'End a real-audio card test when the speaking time is up' is on. Default 10 seconds; range 0 to 60.",
        10, 0, 60, "seconds");

    // Published platform card times

    public static readonly Tunable<int> AiccSpCardPrepSeconds = Int(
        "aicc.speaking.card_prep_seconds", AreaAiccSpeaking, "Preparation time written on a published card",
        "The preparation time a Speaking scenario gets when it is published to the platform's role-play cards. Cards already published keep their time. Default 180 seconds (3 minutes); range 0 to 600.",
        180, 0, 600, "seconds");

    public static readonly Tunable<int> AiccSpCardRolePlaySeconds = Int(
        "aicc.speaking.card_roleplay_seconds", AreaAiccSpeaking, "Role-play time written on a published card",
        "The speaking time a Speaking scenario gets when it is published to the platform's role-play cards. Cards already published keep their time. Default 300 seconds (5 minutes); range 60 to 900.",
        300, 60, 900, "seconds");

    // Deterministic clinical-review checks

    public static readonly Tunable<IReadOnlyList<string>> AiccSpSpecialistTaskTerms = Csv(
        "aicc.speaking.specialist_task_terms", AreaAiccSpeaking, "Task wording that asks for specialist knowledge",
        "Phrases (comma separated) that, in a candidate-card task, ask the candidate to diagnose, interpret results or name a specialist diagnosis. The role-play tests language, not medical knowledge, so a task containing one is reported as a medium finding and printed in the persona PDF's clinical review section. Matched as whole words, ignoring case. Plain 'diagnosis' is deliberately not listed: 'explain the diagnosis' is a normal task.",
        "diagnose,make a diagnosis,establish the diagnosis,differential diagnosis,work out the diagnosis,identify the condition,identify the cause,determine the cause,name the condition,interpret the results,interpret results,interpret the test,interpret the scan,interpret the ECG,interpret the X-ray,interpret the blood,read the ECG");

    // Card shape (one role-play must fit one page and five minutes)

    public static readonly Tunable<int> AiccSpMaxTasks = Int(
        "aicc.speaking.max_tasks", AreaAiccSpeaking, "Most tasks on a candidate card",
        "A role-play lasts five minutes, so the tasks must be prioritised. The generator is told to write no more than this many tasks and the checks report a card that has more as a blocking issue. Default 5; range 3 to 8.",
        5, 3, 8, "tasks");

    public static readonly Tunable<int> AiccSpMaxBackgroundWords = Int(
        "aicc.speaking.max_background_words", AreaAiccSpeaking, "Longest card background",
        "The most words the background of the candidate card and of the role-player card may each have. The generator is told this limit and the checks report a longer background as a blocking issue. Default 120; range 40 to 400.",
        120, 40, 400, "words");

    public static readonly Tunable<int> AiccSpCandidateCardMaxWords = Int(
        "aicc.speaking.candidate_card_max_words", AreaAiccSpeaking, "Words that fit a one-page candidate card",
        "A rough one-page check: when the setting, role, patient line, background and tasks of the candidate card together have more words than this, the checks warn that the printed card may run onto a second page. It is a warning only, counted in words, not a measurement of the printed page. Default 230; range 80 to 800.",
        230, 80, 800, "words");

    public static readonly Tunable<int> AiccSpRolePlayerCardMaxWords = Int(
        "aicc.speaking.roleplayer_card_max_words", AreaAiccSpeaking, "Words that fit a one-page role-player card",
        "A rough one-page check: when the setting, role, background and prompts of the role-player card together have more words than this, the checks warn that the printed card may run onto a second page. It is a warning only, counted in words, not a measurement of the printed page. Default 260; range 80 to 800.",
        260, 80, 800, "words");

    // One-click card generation form

    public static readonly Tunable<IReadOnlyList<string>> AiccSpProfessions = Csv(
        "aicc.speaking.professions", AreaAiccSpeaking, "Professions the Speaking generation form offers",
        "Profession names (comma separated) the one-click generation form offers; the first is the default. Each must be one the platform rulebooks know.",
        "Medicine,Nursing,Dentistry,Pharmacy,Physiotherapy,Dietetics,OccupationalTherapy,Optometry,Podiatry,Radiography,SpeechPathology,Veterinary");

    public static readonly Tunable<IReadOnlyList<string>> AiccSpSettingOptions = Csv(
        "aicc.speaking.setting_options", AreaAiccSpeaking, "Easy setting choices on the Speaking generation form",
        "Where the role-play takes place (comma separated), offered as quick choices next to a free-text 'Other'. The setting is optional: when it is left on Auto it is taken from the description of the patient problem.",
        "GP practice,Outpatient clinic,Emergency department,Hospital ward,Community or home visit,Pharmacy,Dental surgery,Rehabilitation unit");

    public static readonly Tunable<int> AiccSpIdeaMaxChars = Int(
        "aicc.speaking.idea_max_chars", AreaAiccSpeaking, "Longest patient-problem description",
        "The short description of the patient problem on the one-click generation form is cut to this many characters before it reaches a model. It guides which scenario is written; it never changes the format or the rules.",
        1500, 100, 4000, "characters");

    public static readonly Tunable<IReadOnlyList<string>> AiccSpLibraryExcludedProfessions = Csv(
        "aicc.speaking.library_excluded_professions", AreaAiccSpeaking, "Professions kept out of the Speaking Library release",
        "Profession names (comma separated) excluded from the Speaking Library release list; those Factory assets stay in the Factory untouched. Default Medicine,Nursing: the 100-card Library source contains no Medicine or Nursing cards.",
        "Medicine,Nursing");

    public static readonly Tunable<string> AiccSpLibrarySinceUtc = Text(
        "aicc.speaking.library_release_since_utc", AreaAiccSpeaking, "Speaking Library release starts from (UTC)",
        "Only Speaking Factory cards created on or after this UTC instant belong to the Library release list; earlier Factory assets are counted as legacy and never released. Default 2026-12-07T00:00:00Z (the 100-card Library source was imported on 7 Dec 2026 UTC). An unreadable value falls back to the default.",
        "2026-12-07T00:00:00Z");

    public static readonly Tunable<bool> AiccSpLiveTestRequired = Bool(
        "aicc.speaking.live_test_required", AreaAiccSpeaking, "Require real-audio evidence per profession before a card is published",
        "On (the shipped default) = a card may be released when its exact version has a recorded clean review/checks (the dialogue 'Test this card' text test is optional for routine cards and required only when a finding flags a disclosure or behaviour risk) AND its profession has the required number of different cards with a passing real-audio check on the current live voice route ('Different cards per profession that need a passing real-audio check', 2 by owner rule of 10 Dec 2026). A real-audio test of the individual card is never required, but a card whose latest one failed cannot be published until it passes a new one. Off = the recorded review/checks are the publish gate and real-audio tests are recorded as extra evidence.",
        true);

    public static readonly Tunable<bool> AiccSpExposureCheckRequired = Bool(
        "aicc.speaking.exposure_check_required", AreaAiccSpeaking, "Require the candidate exposure check before a card is published",
        "On (the shipped default) = publishing a Speaking scenario runs the candidate exposure check (no hidden fact, persona or role-player field on anything a candidate receives) and refuses to publish while it does not pass. Off = publishing does not run it; the check can still be run by hand.",
        true);

    public static readonly Tunable<IReadOnlyList<string>> AiccSpSafetyTopics = Csv(
        "aicc.speaking.safety_topics", AreaAiccSpeaking, "Clinical-safety topics that need a clinical reviewer",
        "Words or phrases (comma separated) that make a scenario line clinically sensitive. A card, persona or role-player line that names one, or states a dose or result (for example 10 units, 5 mg, 4.2 mmol/L, 8%), and that the scenario's clinicalReviewNotes do not mention is a HIGH finding: the platform card cannot be prepared until a clinical reviewer confirms it and lists it in the notes of a new version. Matched as whole words, ignoring case. The platform never supplies guideline content for them.",
        "insulin,hypoglycaemia,hypoglycemia,hypo,hypos,driving,DVLA,licence,license,overdose,chest pain,suicide,suicidal,self-harm,anticoagulant,warfarin,anaphylaxis,seizure");
}

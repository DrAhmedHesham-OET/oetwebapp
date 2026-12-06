using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// The Speaking Factory's scenario model (spec section 07, "Speaking scenario minimum schema"). One structured record produces BOTH cards, the
// runtime data and the review material. Content is stored as the asset version's JSON (asset type "speaking_scenario"); this file turns it into a
// typed, tolerant read model and owns the small text helpers that the validators, the simulation and the disclosure trace share. Nothing here is
// ever sent to a candidate: the candidate card is rendered by AiccSpCardTemplate from the candidate-safe fields only.

/// <summary>Constants of the Speaking Factory: asset type, document kinds, publication target kinds.</summary>
public static class AiccSp
{
    public const string AssetType = "speaking_scenario";
    public const string TemplateId = "aicc.speaking.card.v1";

    // AiccDocument kinds owned by this module (AiccDocumentKinds already defines licensed_voice and consent_record).
    public const string DocVoicePreset = "voice_preset";
    public const string DocLicensedVoice = AiccDocumentKinds.LicensedVoice;
    public const string DocConsentRecord = AiccDocumentKinds.ConsentRecord;
    public const string DocCardTest = "card_test";
    public const string DocSimulation = "simulation_transcript";
    public const string DocCardLink = "speaking_card_link";
    public const string DocReplay = "transcript_replay";
    public const string DocGeneration = "speaking_generation";

    // Publication targets (AiccPublication.TargetKind is at most 32 characters, TargetRef at most 128).
    public const string TargetCard = "speaking_card";
    public const string TargetMockSet = "mock_set";
    public const string TargetPractice = "practice";
    public const string PracticeLivePatient = "live_patient";

    public const string StepScenario = "sp.scenario";
    public const string StepVariant = "sp.variant";

    // Document statuses (AiccDocument.Status is at most 24 characters).
    public const string StatusPending = "pending";
    public const string StatusApproved = "approved";
    public const string StatusRevoked = "revoked";
    public const string StatusActive = "active";
    public const string StatusRetired = "retired";
    public const string StatusInProgress = "in_progress";
    public const string StatusPassed = "passed";
    public const string StatusFailed = "failed";
    public const string StatusCompleted = "completed";
    /// <summary>An admin discarded an unfinished card test or real-audio test to start a fresh one. The record is kept; it is never a pass or a fail.</summary>
    public const string StatusAbandoned = "abandoned";
}

/// <summary>The five disclosure rules for a hidden fact (spec: volunteered, open question, specific question, after reassurance, never).</summary>
public static class AiccSpDisclosure
{
    public const string Volunteered = "volunteered";
    public const string OpenQuestion = "open_question";
    public const string SpecificQuestion = "specific_question";
    public const string AfterReassurance = "after_reassurance";
    public const string Never = "never";

    public static readonly string[] All = [Volunteered, OpenQuestion, SpecificQuestion, AfterReassurance, Never];

    public static bool IsValid(string value) => All.Contains(value, StringComparer.Ordinal);

    /// <summary>The rules that name a condition: they need a trigger, otherwise there is nothing to check a disclosure against.</summary>
    public static bool NeedsTrigger(string value) => value is OpenQuestion or SpecificQuestion or AfterReassurance;

    public static string Normalise(string? value)
        => (value ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

    /// <summary>The rule in words the patient model (and the internal persona document) can follow. A trigger is a TOPIC, never an exact phrase:
    /// any question that reasonably asks about it unlocks the fact (owner brief, Speaking Factory). <paramref name="alsoAccept"/> lists
    /// equivalent questions or topics the author named; it is appended only for the rules that name a condition.</summary>
    public static string Describe(string disclosure, string trigger, IReadOnlyList<string>? alsoAccept = null)
    {
        var topic = string.IsNullOrWhiteSpace(trigger) ? "the matter described" : trigger.Trim();
        var also = alsoAccept is { Count: > 0 } && NeedsTrigger(disclosure) ? " Also unlocked by: " + string.Join("; ", alsoAccept) + "." : "";
        return disclosure switch
        {
            Volunteered => "Volunteer this early, in your own words, without being asked.",
            OpenQuestion => "Share this on ANY open question that reasonably asks about: " + topic + "." + also,
            SpecificQuestion => "Share this on ANY question that reasonably asks about: " + topic + "." + also,
            AfterReassurance => "Share this once the candidate has reassured you or shown empathy, in any words: " + topic + "." + also,
            Never => "NEVER disclose or confirm this, even when asked directly; deflect in character.",
            _ => "Disclose only when the candidate has earned it.",
        };
    }

    /// <summary>The ONE printed rule of a fact (trigger plus every alsoAccept). The role-player script, the persona and the patient prompt all use it, so they cannot diverge.</summary>
    public static string Rule(AiccSpFact fact) => Describe(fact.Disclosure, fact.Trigger, fact.AlsoAccept);
}

public sealed record AiccSpTask(int Index, string Id, string Text, bool IdSupplied);

public sealed record AiccSpPrompt(int Index, string Id, string Text, IReadOnlyList<string> CoversTaskIds, bool IdSupplied);

/// <param name="Purpose">Why the fact exists. Required for a "never" fact (a fact that is never disclosed and has no purpose must be removed); empty when not supplied.</param>
/// <param name="AlsoAccept">Equivalent questions or topics that unlock the fact as well as <paramref name="Trigger"/>. Empty for older stored versions.</param>
public sealed record AiccSpFact(int Index, string Id, string Text, string Disclosure, string Trigger, IReadOnlyList<string> Keywords, bool IdSupplied,
    string Purpose, IReadOnlyList<string> AlsoAccept);

/// <param name="Ending">A LIKELY natural close, never a script the candidate must reach.</param>
/// <param name="SafetyNet">What the patient should be told to watch for or do if things change (the safety-net item). Empty for older stored versions.</param>
/// <param name="Branches">How the patient reacts to the different ways the candidate may take the conversation. Empty for older stored versions.</param>
public sealed record AiccSpPersona(
    string PatientOrRelative, string EmotionalStance, string CommunicationStyle, string HealthLiteracy, string Name, string Age,
    string OpeningLine, IReadOnlyList<string> Fears, IReadOnlyList<string> ResistancePoints, IReadOnlyList<string> SofteningConditions,
    string ExpectedProgress, string Ending, string SafetyNet, IReadOnlyList<string> Branches);

public sealed record AiccSpScenario(
    string CardType, string ScenarioId, string Profession, string Title, string Topic, string Setting, string Difficulty, string TemplateId,
    IReadOnlyList<string> Objectives,
    string CandidateSetting, string CandidateRole, string CandidatePatient, string CandidatePatientName, string CandidatePatientAge, string CandidateBackground,
    string InterlocutorRole, IReadOnlyList<AiccSpTask> Tasks,
    string InterlocutorBackground, IReadOnlyList<AiccSpPrompt> Prompts,
    AiccSpPersona Persona, IReadOnlyList<AiccSpFact> Facts,
    IReadOnlyList<string> ProhibitedActions, bool ExamNoCoaching, IReadOnlyList<string> ExamHints, IReadOnlyList<string> TeachingSupportLines,
    string ResistanceLevel, IReadOnlyList<string> LayLanguageTriggers, string VoicePresetId,
    // Timing, dose or monitoring claims the author could not take from the source: printed in the internal persona document for a clinical reviewer.
    IReadOnlyList<string> ClinicalReviewNotes);

public sealed record AiccSpParse(AiccSpScenario? Scenario, string? Problem);

/// <summary>Tolerant JSON readers. A missing or mistyped field reads as empty and is reported by the validator, never thrown from here.</summary>
internal static class AiccSpJson
{
    public static JsonElement Obj(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    public static JsonElement Arr(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v : default;

    public static string Str(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => (v.GetString() ?? "").Trim(),
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        };
    }

    public static bool IsTrue(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static IReadOnlyList<string> StrList(JsonElement el, string name)
    {
        var arr = Arr(el, name);
        if (arr.ValueKind != JsonValueKind.Array) return [];
        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
        {
            if (list.Count >= 60) break;
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString())) list.Add(item.GetString()!.Trim());
        }

        return list;
    }
}

public static class AiccSpParser
{
    private const int MaxItems = 60;

    public static AiccSpParse Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AiccSpParse(null, "The scenario is empty.");
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return new AiccSpParse(null, "The scenario must be a JSON object.");
            return new AiccSpParse(Build(doc.RootElement), null);
        }
        catch (JsonException ex)
        {
            return new AiccSpParse(null, $"The scenario is not valid JSON ({ex.Message}).");
        }
    }

    private static AiccSpScenario Build(JsonElement root)
    {
        var candidate = AiccSpJson.Obj(root, "candidateCard");
        var interlocutor = AiccSpJson.Obj(root, "interlocutorCard");
        var persona = AiccSpJson.Obj(root, "persona");
        var behaviour = AiccSpJson.Obj(root, "behaviour");
        var exam = AiccSpJson.Obj(behaviour, "examMode");
        var teaching = AiccSpJson.Obj(behaviour, "teachingMode");
        var voice = AiccSpJson.Obj(root, "voice");

        var setting = AiccSpJson.Str(root, "setting");
        var candidateSetting = AiccSpJson.Str(candidate, "setting");
        var patientOrRelative = AiccSpJson.Str(persona, "patientOrRelative").ToLowerInvariant();
        var personaName = AiccSpJson.Str(persona, "name");
        var personaAge = AiccSpJson.Str(persona, "age");
        var isPatient = patientOrRelative.Length == 0 || patientOrRelative == "patient";
        var interlocutorRole = AiccSpJson.Str(candidate, "interlocutorRole");
        if (interlocutorRole.Length == 0) interlocutorRole = patientOrRelative.Length == 0 ? "Patient" : char.ToUpperInvariant(patientOrRelative[0]) + patientOrRelative[1..];

        return new AiccSpScenario(
            CardType: AiccSpJson.Str(root, "cardType"),
            ScenarioId: AiccSpJson.Str(root, "scenarioId"),
            Profession: AiccSpJson.Str(root, "profession"),
            Title: AiccSpJson.Str(root, "title"),
            Topic: AiccSpJson.Str(root, "topic"),
            Setting: setting.Length > 0 ? setting : candidateSetting,
            Difficulty: AiccSpJson.Str(root, "difficulty").ToLowerInvariant(),
            TemplateId: AiccSpJson.Str(root, "templateId"),
            Objectives: AiccSpJson.StrList(root, "objectives"),
            CandidateSetting: candidateSetting.Length > 0 ? candidateSetting : setting,
            CandidateRole: AiccSpJson.Str(candidate, "candidateRole"),
            CandidatePatient: AiccSpJson.Str(candidate, "patient"),
            CandidatePatientName: AiccSpJson.Str(candidate, "patientName") is { Length: > 0 } cn ? cn : (isPatient ? personaName : ""),
            CandidatePatientAge: AiccSpJson.Str(candidate, "patientAge") is { Length: > 0 } ca ? ca : (isPatient ? personaAge : ""),
            CandidateBackground: AiccSpJson.Str(candidate, "background"),
            InterlocutorRole: interlocutorRole,
            Tasks: ReadTasks(candidate),
            InterlocutorBackground: AiccSpJson.Str(interlocutor, "background"),
            Prompts: ReadPrompts(interlocutor),
            Persona: new AiccSpPersona(
                patientOrRelative, AiccSpJson.Str(persona, "emotionalStance"), AiccSpJson.Str(persona, "communicationStyle"),
                AiccSpJson.Str(persona, "healthLiteracy"), personaName, personaAge, AiccSpJson.Str(persona, "openingLine"),
                AiccSpJson.StrList(persona, "fears"), AiccSpJson.StrList(persona, "resistancePoints"), AiccSpJson.StrList(persona, "softeningConditions"),
                AiccSpJson.Str(persona, "expectedProgress"), AiccSpJson.Str(persona, "ending"),
                AiccSpJson.Str(persona, "safetyNet"), AiccSpJson.StrList(persona, "branches")),
            Facts: ReadFacts(root),
            ProhibitedActions: AiccSpJson.StrList(behaviour, "prohibitedActions"),
            ExamNoCoaching: AiccSpJson.IsTrue(exam, "noCoaching"),
            ExamHints: AiccSpJson.StrList(exam, "hints"),
            TeachingSupportLines: AiccSpJson.StrList(teaching, "supportLines"),
            ResistanceLevel: AiccSpJson.Str(behaviour, "resistance").ToLowerInvariant(),
            LayLanguageTriggers: AiccSpJson.StrList(root, "layLanguageTriggers"),
            VoicePresetId: AiccSpJson.Str(voice, "presetId"),
            ClinicalReviewNotes: AiccSpJson.StrList(root, "clinicalReviewNotes"));
    }

    private static List<AiccSpTask> ReadTasks(JsonElement candidate)
    {
        var list = new List<AiccSpTask>();
        var arr = AiccSpJson.Arr(candidate, "tasks");
        if (arr.ValueKind != JsonValueKind.Array) return list;
        var index = -1;
        foreach (var item in arr.EnumerateArray())
        {
            index++;
            if (list.Count >= MaxItems) break;
            if (item.ValueKind == JsonValueKind.String)
            {
                var text = (item.GetString() ?? "").Trim();
                if (text.Length > 0) list.Add(new AiccSpTask(index, $"t{index + 1}", text, false));
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                var id = AiccSpJson.Str(item, "id");
                list.Add(new AiccSpTask(index, id.Length > 0 ? id : $"t{index + 1}", AiccSpJson.Str(item, "text"), id.Length > 0));
            }
        }

        return list;
    }

    private static List<AiccSpPrompt> ReadPrompts(JsonElement interlocutor)
    {
        var list = new List<AiccSpPrompt>();
        var arr = AiccSpJson.Arr(interlocutor, "prompts");
        if (arr.ValueKind != JsonValueKind.Array) return list;
        var index = -1;
        foreach (var item in arr.EnumerateArray())
        {
            index++;
            if (list.Count >= MaxItems) break;
            if (item.ValueKind == JsonValueKind.String)
            {
                var text = (item.GetString() ?? "").Trim();
                if (text.Length > 0) list.Add(new AiccSpPrompt(index, $"p{index + 1}", text, [], false));
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                var id = AiccSpJson.Str(item, "id");
                var covers = AiccSpJson.StrList(item, "coversTaskIds");
                list.Add(new AiccSpPrompt(index, id.Length > 0 ? id : $"p{index + 1}", AiccSpJson.Str(item, "text"), covers, id.Length > 0));
            }
        }

        return list;
    }

    private static List<AiccSpFact> ReadFacts(JsonElement root)
    {
        var list = new List<AiccSpFact>();
        var arr = AiccSpJson.Arr(root, "hiddenFacts");
        if (arr.ValueKind != JsonValueKind.Array) return list;
        var index = -1;
        foreach (var item in arr.EnumerateArray())
        {
            index++;
            if (list.Count >= MaxItems) break;
            if (item.ValueKind == JsonValueKind.String)
            {
                var text = (item.GetString() ?? "").Trim();
                if (text.Length > 0) list.Add(new AiccSpFact(index, $"f{index + 1}", text, "", "", [], false, "", []));
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                var id = AiccSpJson.Str(item, "id");
                var text = AiccSpJson.Str(item, "fact");
                if (text.Length == 0) text = AiccSpJson.Str(item, "text");
                list.Add(new AiccSpFact(index, id.Length > 0 ? id : $"f{index + 1}", text,
                    AiccSpDisclosure.Normalise(AiccSpJson.Str(item, "disclosure")), AiccSpJson.Str(item, "trigger"),
                    AiccSpJson.StrList(item, "keywords"), id.Length > 0,
                    AiccSpJson.Str(item, "purpose"), AiccSpJson.StrList(item, "alsoAccept")));
            }
        }

        return list;
    }
}

/// <summary>Text helpers shared by the validators, the disclosure trace and the simulation. Pure.</summary>
public static class AiccSpText
{
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "that", "this", "are", "was", "were", "has", "have", "had", "not", "but", "you", "your", "she", "her", "his", "him",
        "they", "them", "their", "from", "into", "about", "been", "being", "would", "could", "should", "will", "can", "may", "might", "than", "then",
        "when", "what", "which", "while", "also", "any", "some", "who", "how", "why", "does", "did", "its", "our", "out", "off", "over", "only", "very",
        "just", "too", "all", "has", "get", "got", "per",
    };

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    // Both question patterns are tested against each CLAUSE of a line, so a question is found anywhere in it ("Thanks for coming in. How have you
    // been feeling?"), not only at its start. A few leading filler words are skipped ("So, and how ..."). Anchoring to the start of a clause keeps
    // a statement such as "I understand what you mean" from counting as a question.
    private const string ClauseStart =
        @"^(?:(?:so|and|now|ok|okay|right|alright|well|then|also|but|first|firstly|next|please|yes|no|sure|um|er|mm|hmm|thanks|thank you)\s+)*";

    private static readonly Regex OpenQuestionStart = new(
        ClauseStart + @"(?:what|how|why|when|where|who|which|tell me|talk me through|walk me through|talk to me about|describe|explain|could you tell|can you tell|could you describe|can you describe|could you explain|can you explain|would you tell|would you describe|could you say more|can you say more|say more|(?:can|could|may) i ask (?:what|how|why|when|where|who|which|about)|i (?:d|would) like to (?:know|hear) (?:what|how|why|when|where|who|which|more|about)|i was wondering (?:what|how|why|when|where|who|which)|go on|anything else|is there anything)\b",
        RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly char[] ClauseBreaks = ['.', '!', '?', ';', ':', ',', '\n'];

    // A clause (already normalised: lower case, "don't" reads "don t") is a question when it starts with a question word, "tell me" / "describe",
    // or an auxiliary INVERTED with its subject ("do you", "is it", "can't you"). A bare auxiliary is not enough: "If you have pain, do let me know"
    // is a request, not a question. "do" and "have" are also imperatives ("Do the exercises", "Have a seat"), so they need a personal subject.
    // Conditional inversions ("Should you need ...", "Had I known ...", "Were you to ...") are deliberately not listed.
    private const string Subject =
        @"(?:i|you|we|he|she|it|they|there|your|my|his|her|our|their|this|that|these|those|the|any|anyone|anybody|anything|someone|somebody|something|everyone|everything)";

    private static readonly Regex QuestionStart = new(
        ClauseStart + @"(?:(?:what|when|how|why|where|who|which|tell me|describe)\b"
                    + @"|(?:do|don\s+t|have|haven\s+t)\s+(?:i|you|we|they|anyone|anybody)\b"
                    + @"|(?:(?:can|could|does|did|is|are|has|would|will|may)(?:n?\s+t)?|won\s+t)\s+" + Subject + @"\b)",
        RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly Regex Reassurance = new(
        @"\b(understand|sorry|worr\w*|reassur\w*|here to help|not alone|normal|common|okay|safe|confiden\w*|support|listen|take your time|no rush|difficult|scary|frightening|must be hard|must be worrying|it s ok|that s ok)\b",
        RegexOptions.CultureInvariant, RegexTimeout);

    // Phrases that coach the candidate: the patient telling the candidate what to ask or say, or talking about the exam itself.
    private static readonly Regex Coaching = new(
        @"(you should ask me|you could ask me|you might want to ask me|you may want to ask me|try asking me|you need to ask me|ask me about|remember to ask|don.?t forget to ask|a good question (would|to) be|hint:|tip:|as the examiner|marking criteria|to score (well|higher)|your score|to get a (good|higher) (score|mark)|you are being (assessed|marked)|well done candidate)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);

    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        var lastSpace = true;
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastSpace = false;
            }
            else if (!lastSpace)
            {
                sb.Append(' ');
                lastSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private static string Stem(string token)
        => token.Length > 4 && token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal) ? token[..^1] : token;

    /// <summary>The significant words of a text: lower case, stemmed a little, no stop words, no very short words (numbers are kept).</summary>
    public static IReadOnlyList<string> Tokens(string? text)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var token = Stem(raw);
            if (token.Length < 3 && !token.All(char.IsDigit)) continue;
            if (Stop.Contains(token)) continue;
            if (seen.Add(token)) result.Add(token);
        }

        return result;
    }

    public static HashSet<string> TokenSet(string? text) => new(Tokens(text), StringComparer.Ordinal);

    /// <summary>The share (0 to 1) of <paramref name="needles"/> that appears in <paramref name="haystack"/>. 0 for an empty needle list.</summary>
    public static double Overlap(IReadOnlyList<string> needles, HashSet<string> haystack)
        => needles.Count == 0 ? 0 : needles.Count(haystack.Contains) / (double)needles.Count;

    /// <summary>True when the words of <paramref name="phrase"/> occur, in order and as whole words, inside the already normalised <paramref name="normalisedHaystack"/>.</summary>
    public static bool ContainsPhrase(string normalisedHaystack, string? phrase)
    {
        var needle = Normalize(phrase);
        return needle.Length > 0 && (" " + normalisedHaystack + " ").Contains(" " + needle + " ", StringComparison.Ordinal);
    }

    public static string Clip(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max].TrimEnd() + "...";
    }

    private static bool SafeMatch(Regex regex, string input)
    {
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool AnyClause(Regex regex, string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        foreach (var clause in line.Split(ClauseBreaks, StringSplitOptions.RemoveEmptyEntries))
        {
            if (SafeMatch(regex, Normalize(clause))) return true;
        }

        return false;
    }

    /// <summary>True when the line holds a question anywhere: a question mark, or a clause that starts like a question ("Right. Do you smoke at
    /// all"). Word matching only: it can miss a question and can see one that is not there.</summary>
    public static bool IsQuestion(string line)
        => !string.IsNullOrEmpty(line) && (line.Contains('?') || AnyClause(OpenQuestionStart, line) || AnyClause(QuestionStart, line));

    /// <summary>An open question invites a free answer (what, how, tell me ...). It is looked for in every clause of the line, not only at the
    /// start of the line. A yes/no question is specific but not open.</summary>
    public static bool IsOpenQuestion(string line) => AnyClause(OpenQuestionStart, line);

    public static bool HasReassurance(string line) => SafeMatch(Reassurance, Normalize(line));

    public static bool HasCoaching(string line) => !string.IsNullOrWhiteSpace(line) && SafeMatch(Coaching, line);

    // QA 6 Dec 2026: words that say HOW a trigger is asked, never WHAT about, so they cannot arm a fact on their own.
    private static readonly HashSet<string> TriggerGeneric = new(StringComparer.Ordinal)
    {
        "ask", "asks", "asked", "asking", "candidate", "patient", "client", "owner", "carer", "relative", "question", "enquire", "enquires", "inquire",
        "inquires", "explore", "explores", "mention", "mentions", "discus", "discuss", "raise", "raises", "today", "day", "time", "now", "well", "doing",
        "feel", "feeling", "thing", "more", "history", "detail", "specific", "specifically", "directly", "open", "general", "current", "currently",
        "recent", "recently", "how", "his", "her", "their", "topic",
    };

    // A line made only of these words (after a self-introduction is removed) is a greeting, never a question about a hidden fact.
    private static readonly HashSet<string> GreetingWords = new(StringComparer.Ordinal)
    {
        "hello", "hey", "hiya", "good", "morning", "afternoon", "evening", "today", "nice", "meet", "pleased", "welcome", "thank", "thanks", "come",
        "coming", "seat", "please", "name", "call", "prefer", "introduce", "myself", "fine", "okay", "doing", "there", "dear", "lovely", "great",
        "doctor", "nurse", "dentist", "pharmacist", "physiotherapist", "physio", "radiographer", "dietitian", "dietician", "therapist", "optometrist",
        "podiatrist", "speech", "pathologist", "vet", "veterinarian", "surgeon", "student", "here", "team", "practice", "clinic", "hospital", "ward",
        "one", "who", "will", "looking", "after", "seeing", "see", "first", "let", "start",
    };

    private static readonly Regex SelfIntroduction = new(
        @"\b(?:i am|i m|my name is|this is|im)\s+(?:(?:dr|doctor|nurse|mr|mrs|ms|miss)\s+)?[a-z]+(?:\s+[a-z]+)?",
        RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly string[] RootSuffixes = ["ings", "ing", "ers", "er", "ed", "es", "s"];

    /// <summary>A crude word root so "smoke", "smokes", "smoker" and "smoking" compare equal in trigger matching.</summary>
    public static string Root(string token)
    {
        foreach (var suffix in RootSuffixes)
        {
            if (token.Length - suffix.Length >= 3 && token.EndsWith(suffix, StringComparison.Ordinal))
            {
                token = token[..^suffix.Length];
                break;
            }
        }

        return token.Length > 3 && token.EndsWith('e') ? token[..^1] : token;
    }

    /// <summary>The distinctive word roots of a trigger topic (generic asking words removed). When every word is generic, all of them are kept.</summary>
    public static IReadOnlyList<string> TriggerRoots(string? trigger)
    {
        var tokens = Tokens(trigger);
        var distinctive = tokens.Where(t => !TriggerGeneric.Contains(t)).ToList();
        return (distinctive.Count > 0 ? distinctive : tokens.ToList()).Select(Root).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>True when the line is only a greeting or a self-introduction ("Hello, good morning, I am Dr Khan, how are you today?").</summary>
    public static bool IsGreetingOnly(string? line)
    {
        var norm = Normalize(line);
        if (norm.Length == 0) return false;
        string rest;
        try
        {
            rest = SelfIntroduction.Replace(norm, " ");
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        var hadGreeting = rest.Length != norm.Length || Normalize(line).Split(' ').Any(w => w is "hello" or "hi" or "hey" or "hiya" or "morning" or "afternoon" or "evening");
        return hadGreeting && Tokens(rest).All(GreetingWords.Contains);
    }
}

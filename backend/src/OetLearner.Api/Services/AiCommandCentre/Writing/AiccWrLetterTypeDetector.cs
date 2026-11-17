using System.Text.RegularExpressions;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrAlternative(string Code, string Label, double Score);

public sealed record AiccWrLetterTypeGuess(
    string Code, string Label, double Confidence, string Level, IReadOnlyList<string> Reasons, IReadOnlyList<AiccWrAlternative> Alternatives);

public sealed record AiccWrProfessionGuess(string? Value, double Confidence, string Level, IReadOnlyList<string> Reasons);

/// <summary>What the platform infers from the task, the case notes and the letter (or, for generation, from the owner's one-sentence idea). A suggestion
/// the owner can always change, never a decision: <c>Mode</c> is <c>letter_only</c> when there are no case notes.</summary>
public sealed record AiccWrDetection(AiccWrLetterTypeGuess LetterType, AiccWrProfessionGuess Profession, bool HasTask, bool HasCaseNotes, string Mode);

/// <summary>
/// Pure, free and deterministic detection of the OET letter type (LT-RR, LT-UR, LT-DG, LT-TR, LT-NM, LT-OT) and of the profession, with a confidence and the
/// reasons. It reads wording only: no model call, no stored data. The task counts most (it says what the letter is for), the letter next, the case notes least.
/// A confidence below the medium threshold means "no clear signal": the caller shows it with a warning and lets the owner choose.
/// </summary>
public static class AiccWrLetterTypeDetector
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    public const string ModeFull = "full";
    public const string ModeLetterOnly = "letter_only";

    private sealed record Signal(string Type, Regex Pattern, double Weight, string Meaning);

    private static Signal S(string type, string pattern, double weight, string meaning) => new(type, new Regex(pattern, Opts, Timeout), weight, meaning);

    // Generic referral wording scores for the referral types; urgency wording decides between routine and urgent.
    private const string Referral = "referral";
    private const string Urgent = "urgent";

    private static readonly Signal[] TypeSignals =
    [
        S(Referral, @"\brefer(?:red|ral|rals|ring)?\b", 3, "a referral"),
        S(Referral, @"\b(?:grateful|appreciate) if you (?:could|would) (?:see|assess|review|examine|investigate|advise)\b", 2.5, "a request that the reader sees the patient"),
        S(Referral, @"\bfor (?:your )?(?:opinion|assessment|further (?:management|investigation|evaluation)|specialist)\b", 2, "a request for an opinion or assessment"),
        S(Urgent, @"\burgent(?:ly)?\b", 3, "urgency"),
        S(Urgent, @"\b(?:as soon as possible|at the earliest|without delay|immediate(?:ly)?|same[- ]day|within (?:24|48|72) hours|two[- ]week wait|2ww|red flag)\b", 3, "a short time frame"),
        S(Urgent, @"\bsuspected (?:cancer|malignan\w*|sepsis|stroke|cauda equina)\b", 2, "a suspected serious condition"),
        S("LT-DG", @"\bdischarg(?:e|ed|es|ing)\b", 3, "a discharge"),
        S("LT-DG", @"\b(?:going|return(?:ed|ing)?) home\b", 1.5, "going home"),
        S("LT-DG", @"\bfollow[- ]?up (?:in|with|by|at) (?:the )?(?:community|your|GP|practice|clinic)\b", 1.5, "follow-up after leaving hospital"),
        S("LT-TR", @"\btransfer(?:red|ring|s)?\b", 3, "a transfer"),
        S("LT-TR", @"\b(?:nursing home|aged[- ]care|residential (?:care|home)|care home|rehabilitation (?:unit|facility|centre|center)|step[- ]down|long[- ]term care)\b", 2, "a move to another care setting"),
        S("LT-TR", @"\b(?:take over|continue|assume) (?:his|her|their|the patient'?s) care\b|\bhandover of care\b", 2, "handing over care"),
        S("LT-NM", @"\b(?:employer|employment|workplace|human resources|school|teacher|head ?teacher|university|college|insurer|insurance|solicitor|lawyer|housing|council|licensing|DVLA|driving licen[cs]e)\b", 2.5, "a reader who is not a health professional"),
        S("LT-NM", @"\b(?:fit note|sick note|fitness for work|return to work|off work|certificate)\b", 2, "work or certification"),
    ];

    private static readonly (string Code, string Label)[] Types =
    [
        (WritingLetterTypeTaxonomy.RoutineReferral, "Routine referral"),
        (WritingLetterTypeTaxonomy.UrgentReferral, "Urgent referral"),
        (WritingLetterTypeTaxonomy.Discharge, "Discharge"),
        (WritingLetterTypeTaxonomy.Transfer, "Transfer"),
        (WritingLetterTypeTaxonomy.NonMedical, "Non-medical"),
        (WritingLetterTypeTaxonomy.OtherLetters, "Other letters"),
    ];

    private sealed record ProfessionSignal(string Profession, Regex Pattern, double Weight, string Meaning);

    private static ProfessionSignal P(string profession, string pattern, double weight, string meaning) => new(profession, new Regex(pattern, Opts, Timeout), weight, meaning);

    private static readonly ProfessionSignal[] ProfessionSignals =
    [
        P("Nursing", @"\b(?:registered nurse|staff nurse|community nurse|district nurse|ward nurse|practice nurse|nurse practitioner|nurses?|nursing|ward sister|health visitor)\b", 3, "nursing wording"),
        P("Pharmacy", @"\b(?:pharmacists?|pharmacy|dispens(?:e|ed|ing)|community pharmacy|medicines? review|medication review)\b", 3, "pharmacy wording"),
        P("Physiotherapy", @"\b(?:physiotherapists?|physio|physiotherapy|range of movement|rehabilitation exercises?|mobilis\w+)\b", 3, "physiotherapy wording"),
        P("Dentistry", @"\b(?:dentists?|dental|teeth|tooth|endodont\w*|periodont\w*|orthodont\w*|extraction|root canal)\b", 3, "dental wording"),
        P("Dietetics", @"\b(?:dietitians?|dieticians?|dietetic\w*|dietary (?:plan|advice|intake))\b", 3, "dietetic wording"),
        P("OccupationalTherapy", @"\boccupational therap\w+\b", 3, "occupational therapy wording"),
        P("Optometry", @"\b(?:optometrists?|visual acuity|refraction|eye test|intraocular pressure)\b", 3, "optometry wording"),
        P("Podiatry", @"\b(?:podiatrists?|podiatry|chiropod\w*|foot ulcer|nail surgery)\b", 3, "podiatry wording"),
        P("Radiography", @"\b(?:radiographers?|radiography|imaging department)\b", 3, "radiography wording"),
        P("SpeechPathology", @"\b(?:speech (?:pathologist|therapist|and language therapist)|dysphagia|aphasia|swallow(?:ing)? assessment)\b", 3, "speech pathology wording"),
        P("Veterinary", @"\b(?:veterinar\w+|vet|livestock|canine|feline)\b", 3, "veterinary wording"),
        P("Medicine", @"\b(?:doctors?|physicians?|general practitioner|GP|consultant|registrar|junior doctor|house officer|resident|diagnos\w+|prescrib\w+)\b", 1.5, "medical wording"),
    ];

    /// <summary>Confidence from the winning score and its margin over the runner-up: a lone strong signal reads medium, two agreeing signals read high.</summary>
    private static double ConfidenceOf(double top, double second) => top <= 0 ? 0 : Math.Min(0.97, top / (top + second + 1.5));

    public static string LevelOf(double confidence)
        => confidence >= Tunables.AiccWrDetectHighConfidence.Value ? "high"
            : confidence >= Tunables.AiccWrDetectMediumConfidence.Value ? "medium"
            : "low";

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static string? FirstMatch(Regex pattern, string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            var m = pattern.Match(text);
            return m.Success ? Clip(m.Value.Trim(), 60) : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>The letter type and profession for an assessment (task, case notes, letter) or a generation idea (pass it as <paramref name="task"/>).</summary>
    /// <param name="allowedProfessions">Professions the platform may suggest (the Writing Factory's list). A signal for any other profession is mentioned but never suggested.</param>
    /// <param name="fallbackType">The type returned, with low confidence, when nothing in the text points to one.</param>
    public static AiccWrDetection Detect(string? task, string? caseNotes, string? letter, IReadOnlyList<string> allowedProfessions, string fallbackType = WritingLetterTypeTaxonomy.OtherLetters)
    {
        var sources = new (string Name, string Text, double Mult)[]
        {
            ("the task", task ?? string.Empty, 1.0),
            ("the letter", letter ?? string.Empty, 0.7),
            ("the case notes", caseNotes ?? string.Empty, 0.35),
        };

        var scores = Types.ToDictionary(t => t.Code, _ => 0.0, StringComparer.Ordinal);
        var reasons = Types.ToDictionary(t => t.Code, _ => new List<string>(), StringComparer.Ordinal);
        double referral = 0, urgent = 0;
        var referralReasons = new List<string>();
        var urgentReasons = new List<string>();

        foreach (var (name, text, mult) in sources)
        {
            if (text.Length == 0) continue;
            foreach (var signal in TypeSignals)
            {
                var hit = FirstMatch(signal.Pattern, text);
                if (hit is null) continue;
                var points = signal.Weight * mult;
                var reason = $"{Cap(name)} mentions \"{hit}\" ({signal.Meaning}).";
                switch (signal.Type)
                {
                    case Referral:
                        referral += points;
                        referralReasons.Add(reason);
                        break;
                    case Urgent:
                        urgent += points;
                        urgentReasons.Add(reason);
                        break;
                    default:
                        scores[signal.Type] += points;
                        reasons[signal.Type].Add(reason);
                        break;
                }
            }
        }

        // Urgent wording only means an urgent REFERRAL when the letter refers at all; an urgent discharge note stays a discharge.
        if (referral > 0 && urgent > 0)
        {
            scores[WritingLetterTypeTaxonomy.UrgentReferral] = referral + urgent * 1.5;
            scores[WritingLetterTypeTaxonomy.RoutineReferral] = referral * 0.6;
            reasons[WritingLetterTypeTaxonomy.UrgentReferral].AddRange(referralReasons);
            reasons[WritingLetterTypeTaxonomy.UrgentReferral].AddRange(urgentReasons);
            reasons[WritingLetterTypeTaxonomy.RoutineReferral].AddRange(referralReasons);
        }
        else if (referral > 0)
        {
            scores[WritingLetterTypeTaxonomy.RoutineReferral] = referral;
            reasons[WritingLetterTypeTaxonomy.RoutineReferral].AddRange(referralReasons);
        }

        var ranked = scores.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ToList();
        AiccWrLetterTypeGuess guess;
        if (ranked.Count == 0)
        {
            var label = LabelOf(fallbackType);
            guess = new AiccWrLetterTypeGuess(fallbackType, label, 0.2, "low",
                ["Nothing in the text points clearly to one letter type, so " + label + " is only a placeholder. Please choose the type."], []);
        }
        else
        {
            var top = ranked[0];
            var second = ranked.Count > 1 ? ranked[1].Value : 0;
            var confidence = Math.Round(ConfidenceOf(top.Value, second), 2);
            guess = new AiccWrLetterTypeGuess(
                top.Key, LabelOf(top.Key), confidence, LevelOf(confidence), reasons[top.Key].Distinct().Take(4).ToList(),
                ranked.Skip(1).Take(3).Select(kv => new AiccWrAlternative(kv.Key, LabelOf(kv.Key), Math.Round(kv.Value, 2))).ToList());
        }

        var hasTask = !string.IsNullOrWhiteSpace(task);
        var hasNotes = !string.IsNullOrWhiteSpace(caseNotes);
        return new AiccWrDetection(guess, DetectProfession(sources, allowedProfessions), hasTask, hasNotes, hasNotes ? ModeFull : ModeLetterOnly);
    }

    private static string Cap(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];

    public static string LabelOf(string code) => Types.FirstOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase)).Label ?? code;

    private static AiccWrProfessionGuess DetectProfession((string Name, string Text, double Mult)[] sources, IReadOnlyList<string> allowed)
    {
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, text, mult) in sources)
        {
            if (text.Length == 0) continue;
            foreach (var signal in ProfessionSignals)
            {
                var hit = FirstMatch(signal.Pattern, text);
                if (hit is null) continue;
                scores[signal.Profession] = scores.GetValueOrDefault(signal.Profession) + signal.Weight * mult;
                if (!reasons.TryGetValue(signal.Profession, out var list)) reasons[signal.Profession] = list = [];
                list.Add($"{Cap(name)} mentions \"{hit}\" ({signal.Meaning}).");
            }
        }

        if (scores.Count == 0) return new AiccWrProfessionGuess(null, 0, "none", ["No wording in the text points to a profession."]);
        var ranked = scores.OrderByDescending(kv => kv.Value).ToList();
        var top = ranked[0];
        var second = ranked.Count > 1 ? ranked[1].Value : 0;
        var confidence = Math.Round(ConfidenceOf(top.Value, second), 2);
        var topReasons = reasons[top.Key].Distinct().Take(3).ToList();

        var supported = allowed.FirstOrDefault(a => string.Equals(a.Replace(" ", ""), top.Key, StringComparison.OrdinalIgnoreCase));
        if (supported is null)
        {
            topReasons.Add($"{top.Key} looks likely, but it is not one of the professions switched on for this tool, so choose the profession yourself.");
            return new AiccWrProfessionGuess(null, confidence, LevelOf(confidence), topReasons);
        }

        return new AiccWrProfessionGuess(supported, confidence, LevelOf(confidence), topReasons);
    }
}

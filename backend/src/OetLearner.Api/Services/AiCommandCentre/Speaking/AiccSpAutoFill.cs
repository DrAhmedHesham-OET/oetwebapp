using System.Text.RegularExpressions;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

public sealed record AiccSpCardTypeOption(string Code, string Label);

public sealed record AiccSpCardTypeGuess(string Code, string Label, IReadOnlyList<string> Reasons);

/// <summary>What the platform decided for the Speaking fields the owner left on Auto, and why.</summary>
public sealed record AiccSpResolvedRequest(
    string Profession, string CardType, string CardTypeLabel, bool CardTypeAuto, string? Setting, bool SettingAuto, IReadOnlyList<string> Reasons);

/// <summary>The jobs of one click of Generate: they are created AND already asked to run (the ai-worker performs them).</summary>
public sealed record AiccSpGenerateNowResult(string BatchKey, AiccSpResolvedRequest Resolved, IReadOnlyList<AiccJobDetail> Items);

/// <summary>Pure, free suggestions for the Speaking generation form: the card type from the owner's description of the patient problem, and the setting when the
/// description names one of the quick-choice settings. A suggestion only: the owner can always choose, and the model fills in whatever is left on Auto.</summary>
public static class AiccSpAutoFill
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    public static readonly IReadOnlyList<AiccSpCardTypeOption> CardTypes =
    [
        new("first_visit", "First visit"),
        new("follow_up", "Follow-up visit"),
        new("already_known_patient", "Patient you already know"),
        new("examination", "Examination"),
        new("emergency", "Emergency"),
        new("breaking_bad_news", "Breaking bad news"),
        new("angry_patient", "Angry or upset patient"),
        new("reluctant_patient", "Reluctant patient"),
        new("other", "Other"),
    ];

    // Most specific first: the first rule that matches wins.
    private static readonly (string Code, Regex Pattern, string Meaning)[] Rules =
    [
        ("breaking_bad_news", new Regex(@"\b(?:bad news|terminal|palliative|prognosis|life[- ]limiting|cancer diagnosis|diagnosed with (?:cancer|a terminal)|dying|death|bereave\w*)\b", Opts, Timeout), "bad news or a poor prognosis"),
        ("angry_patient", new Regex(@"\b(?:angry|furious|aggressive|irate|frustrated|shouting|abusive|hostile|upset)\b", Opts, Timeout), "an angry or upset patient"),
        ("reluctant_patient", new Regex(@"\b(?:reluctan\w*|refus\w*|unwilling|declin\w*|does not want|doesn't want|non-?complian\w*|resist\w*|hesitan\w*|afraid of)\b", Opts, Timeout), "a reluctant patient"),
        ("emergency", new Regex(@"\b(?:emergency|collapse\w*|resuscitat\w*|unconscious|ambulance|acute (?:chest|abdominal)|chest pain|anaphyla\w*)\b", Opts, Timeout), "an emergency"),
        ("already_known_patient", new Regex(@"\b(?:known to you|regular patient|long[- ]term patient|existing patient|you already know|knows? the patient)\b", Opts, Timeout), "a patient you already know"),
        ("follow_up", new Regex(@"\b(?:follow[- ]?up|returns? (?:for|to)|came back|second visit|review (?:visit|appointment)|results? (?:of|from))\b", Opts, Timeout), "a follow-up visit"),
        ("examination", new Regex(@"\b(?:examin\w*|physical exam\w*|inspect\w*|palpat\w*)\b", Opts, Timeout), "an examination"),
        ("first_visit", new Regex(@"\b(?:first visit|new patient|first time|first consultation|first appointment)\b", Opts, Timeout), "a first visit"),
    ];

    public static string LabelOf(string code) => CardTypes.FirstOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase))?.Label ?? code;

    public static AiccSpCardTypeGuess SuggestCardType(string? text)
    {
        var value = text ?? string.Empty;
        foreach (var (code, pattern, meaning) in Rules)
        {
            try
            {
                var m = pattern.Match(value);
                if (m.Success) return new AiccSpCardTypeGuess(code, LabelOf(code), [$"Your description mentions \"{Clip(m.Value.Trim(), 40)}\" ({meaning})."]);
            }
            catch (RegexMatchTimeoutException)
            {
                // A pattern that times out is skipped.
            }
        }

        return new AiccSpCardTypeGuess("first_visit", LabelOf("first_visit"), ["Your description does not point to one card type, so First visit was used. Choose another type if it is wrong."]);
    }

    /// <summary>The quick-choice setting the description names (for example "outpatient clinic"), or null when it names none.</summary>
    public static string? FindSetting(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var option in Tunables.AiccSpSettingOptions.Value)
        {
            var o = option.Trim();
            if (o.Length > 0 && text.Contains(o, StringComparison.OrdinalIgnoreCase)) return o;
        }

        return null;
    }

    /// <summary>The profession a description is about: a profession named by its wording (nurse, pharmacist ...) wins over the word "medicine", then a profession named outright,
    /// then a medical wording. Null when the description names none, so the caller uses its default.</summary>
    public static (string? Profession, string Reason) FindProfession(string? text, IReadOnlyList<string> allowed)
    {
        var value = text ?? string.Empty;
        var guess = AiccWrLetterTypeDetector.Detect(value, null, null, allowed).Profession;
        if (guess.Value is { } wording && !string.Equals(wording, "Medicine", StringComparison.OrdinalIgnoreCase))
            return (wording, $"Profession {wording} was taken from the wording of your description.");
        foreach (var name in allowed)
        {
            var spaced = Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ", RegexOptions.CultureInvariant, Timeout);
            if (value.Contains(name, StringComparison.OrdinalIgnoreCase) || value.Contains(spaced, StringComparison.OrdinalIgnoreCase))
                return (name, $"Profession {name} is named in your description.");
        }

        return guess.Value is { } medical ? (medical, $"Profession {medical} was taken from the wording of your description.") : (null, string.Empty);
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}

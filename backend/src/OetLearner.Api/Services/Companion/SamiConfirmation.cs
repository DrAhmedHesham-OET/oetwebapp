namespace OetLearner.Api.Services.Companion;

/// <summary>
/// Structural checks behind "high-impact fact confirmation" (SAMI query bank
/// section 6): a value read from a screenshot, a PDF or a voice note — an exam
/// date, a sub-test score, a profession — must be SHOWN to the learner and
/// CONFIRMED by them before it becomes a saved fact.
///
/// <para>
/// Before this, that contract lived only in the prompt and in one "same turn"
/// check: a later message of any kind — "thanks", or text inside a stored PDF the
/// model re-reads — could be taken as the yes. These checks look at what the
/// learner actually typed in the confirming turn, in English or Arabic.
/// </para>
/// </summary>
public static class SamiConfirmation
{
    /// <summary>Sources whose values were READ from something other than the learner's own typing.</summary>
    public static bool IsFileDerivedSource(string? source) =>
        source is not null
        && (string.Equals(source, "screenshot", StringComparison.OrdinalIgnoreCase)
            || string.Equals(source, "result_pdf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(source, "voice_note", StringComparison.OrdinalIgnoreCase));

    private static readonly HashSet<string> Affirmative = Build(
        "yes yeah yep yup yea confirm confirmed correct right ok okay sure save approve approved proceed agree agreed "
        + "good perfect fine accurate "
        + "نعم ايوه ايوا ايوة اجل اه تمام صح صحيح صحيحه موافق موافقه اكد اكدت اكده احفظ احفظها احفظهم خلاص ماشي اوكي اوك مظبوط مضبوط");

    private static readonly HashSet<string> Negative = Build(
        "no nope not dont wrong incorrect change edit fix cancel wait stop never don mistake "
        + "لا لن مش غلط خطا غير عدل عدلي الغاء الغ الغي انتظر استني استنى وقف مو");

    private static HashSet<string> Build(string words)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            set.Add(SamiText.Normalize(word));
        }

        return set;
    }

    /// <summary>
    /// True when the learner's message is a plain, short yes and nothing in it
    /// qualifies or retracts it ("yes but change the date" is not a yes).
    /// </summary>
    public static bool IsExplicit(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;

        // "Is that right?" asks; it does not confirm.
        if (message.Contains('?') || message.Contains('؟')) return false;

        var tokens = SamiText.Normalize(message)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Length > 25) return false;

        var affirmed = false;
        foreach (var token in tokens)
        {
            if (Negative.Contains(token)) return false;
            if (Affirmative.Contains(token)) affirmed = true;
        }

        return affirmed;
    }

    private static readonly string[] MonthNames =
    [
        "january", "february", "march", "april", "may", "june",
        "july", "august", "september", "october", "november", "december",
    ];

    /// <summary>
    /// True when the learner's own message states this date (numeric in any
    /// day/month order, or with an English month name). Used so an exam date the
    /// model read from a file is never applied just because the model said so.
    /// </summary>
    public static bool MessageStatesDate(string? message, DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;

        var tokens = new HashSet<string>(
            SamiText.Normalize(message).Split(' ', StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);

        var year = date.Year.ToString();
        if (!tokens.Contains(year)) return false;

        bool HasNumber(int value) =>
            tokens.Contains(value.ToString()) || tokens.Contains(value.ToString("00"));

        if (!HasNumber(date.Day)) return false;

        if (HasNumber(date.Month)) return true;

        var name = MonthNames[date.Month - 1];
        return tokens.Contains(name) || tokens.Contains(name[..3]);
    }
}

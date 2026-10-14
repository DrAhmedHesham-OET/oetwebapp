using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Companion;

/// <summary>How a learner writes, so a fixed answer can be given in kind.</summary>
public enum SamiArabicStyle
{
    /// <summary>Not Arabic: English, or too little to tell.</summary>
    None,

    /// <summary>Arabic script, formal / Modern Standard (also the default for Arabic script).</summary>
    Msa,

    /// <summary>Arabic script, Egyptian colloquial.</summary>
    Egyptian,

    /// <summary>Arabic written in Latin letters and digits ("3ayez a2ol...", "feen el recalls").</summary>
    Franco,
}

/// <summary>
/// Detects the learner's written Arabic style from the message alone (owner
/// decision, 13 Oct 2026: answer in Modern Standard Arabic, Egyptian dialect, or
/// mirror the learner including Arabic in English letters).
///
/// <para>
/// <b>Conservative on purpose.</b> A wrong guess makes a fixed answer read oddly,
/// never wrong: the facts, the links and the entitlement are identical in every
/// style. So Franco needs strong evidence (an Arabic chat-digit word, or two weaker
/// markers) so ordinary English never trips it, and Egyptian needs at least one
/// marker that Modern Standard Arabic does not use.
/// </para>
/// </summary>
public static class SamiArabicStyleDetector
{
    // Normalised forms (SamiText.Normalize folds alef variants, ya/alef-maqsura, ta marbuta).
    private static readonly HashSet<string> Egyptian = new(StringComparer.Ordinal)
    {
        "فين", "ازاي", "ازي", "ايه", "ايي", "عايز", "عايزه", "عاوز", "عاوزه", "دلوقتي", "دلوقت", "كده", "كدا",
        "ده", "دي", "دا", "دول", "مش", "بتاع", "بتاعه", "بتاعتي", "بتاعتك", "بتاعتنا", "عشان", "لسه", "ليه",
        "امتي", "كام", "مفيش", "وديني", "هفتح", "هتفتح", "بقي", "اوي", "احنا", "انتو", "حاجه", "اللي", "علشان",
        "ممكن", "طب", "اهو", "يلا", "معلش", "تمام",
        // Dialect imperatives with the "for me" clitic, and "mine / with me": the commonest ways an
        // Egyptian learner asks Sami to do something, none of which Modern Standard Arabic uses.
        "بتاعي", "معايا", "معايه", "ينفع", "رجعني", "ورني", "وريني", "افتحلي", "صححلي", "اديني", "قيملي",
        "اعملي", "انسخلي", "اكتبلي", "ابعتلي", "هاتلي", "اختبرني", "قولي", "فتحلي",
    };

    private static readonly HashSet<string> Msa = new(StringComparer.Ordinal)
    {
        "اين", "كيف", "ماذا", "هل", "اريد", "لماذا", "متي", "هذا", "هذه", "ذلك", "يمكنني", "اود", "لدي", "ليس",
        "لا", "سوف", "الذي", "التي", "حيث", "عليك", "يجب",
    };

    // Words that are Franco-Arabic and not English, whatever their letters.
    private static readonly HashSet<string> FrancoStrong = new(StringComparer.OrdinalIgnoreCase)
    {
        "fein", "feen", "fen", "ezay", "ezzay", "ezai", "keda", "kda", "mesh", "msh", "bta3", "bta3a", "bta3ty",
        "wadini", "wedini", "ya3ni", "yaany", "mafeesh", "mafish", "3andy", "3andi", "delwa2ty", "dlwa2ty",
        "dilwa2ty", "ayez", "ayza", "aiz", "ayz", "3ayez", "3ayza", "3ashan", "3shan", "3lshan", "lessa", "leh",
        "emta", "ahsan", "yalla", "malesh", "tamam",
    };

    // Short words that are also real English or too common to decide on their own.
    private static readonly HashSet<string> FrancoWeak = new(StringComparer.OrdinalIgnoreCase)
    {
        "el", "ya", "fi", "eh", "law", "men", "ala", "w", "lel", "da", "dy", "di", "ana", "enta", "enti",
        "kam", "bas", "awy", "gdn", "gedan",
    };

    private static readonly Regex FrancoDigitWord = new(
        @"^(?:[a-z]+[2356789][a-z]*|[2356789][a-z]{2,})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Ordinals and clock times ("2nd", "7am"), a number glued to an English label ("part2",
    // "task3"), and a few well-known letter-digit words that are not Arabic chat spelling.
    private static readonly Regex NotFranco = new(
        @"^(?:\d{1,2}(?:st|nd|rd|th|am|pm)"
        + @"|(?:part|task|unit|step|section|module|lesson|chapter|book|test|exam|paper|page|set|day|week|level|class"
        + @"|session|question|q|slide|video|audio|mock|card|case|form|type|grade|band|score|point|item|row|no|number"
        + @"|num|v|ver|version|win|ios|mp)\d+"
        + @"|b2[bc]|h2o|w3c|y2k)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WordSplit = new(
        @"[^\p{L}\p{N}]+", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// The style the message is written in. <paramref name="script"/> is the result of
    /// <see cref="SamiText.DetectScript"/> for the same message.
    /// </summary>
    public static SamiArabicStyle Detect(string? message, SamiScript script)
    {
        if (string.IsNullOrWhiteSpace(message)) return SamiArabicStyle.None;

        if (script == SamiScript.Arabic || script == SamiScript.Mixed)
        {
            var egyptian = 0;
            var msa = 0;
            foreach (var token in WordSplit.Split(SamiText.Normalize(message)))
            {
                if (token.Length == 0) continue;
                if (Egyptian.Contains(token)) egyptian++;
                else if (Msa.Contains(token)) msa++;
            }

            return egyptian > 0 && egyptian >= msa ? SamiArabicStyle.Egyptian : SamiArabicStyle.Msa;
        }

        var strong = 0;
        var weak = 0;
        foreach (var raw in WordSplit.Split(message))
        {
            if (raw.Length < 2) continue;
            if (NotFranco.IsMatch(raw)) continue;

            if (FrancoStrong.Contains(raw) || FrancoDigitWord.IsMatch(raw)) strong++;
            else if (FrancoWeak.Contains(raw)) weak++;
        }

        return strong >= 1 || weak >= 2 ? SamiArabicStyle.Franco : SamiArabicStyle.None;
    }
}

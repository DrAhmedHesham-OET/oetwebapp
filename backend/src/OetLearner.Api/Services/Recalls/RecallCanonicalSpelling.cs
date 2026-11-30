using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Recalls;

/// <summary>
/// The ONE definition of what a Recall word's spelling is (owner brief, 9 Nov 2026,
/// "Recalls: British English + duplicate cleanup"; <c>docs/RECALLS-BRITISH-CANONICAL-2026-11-09.md</c>).
///
/// Three jobs, all pure functions:
/// <list type="number">
/// <item><see cref="Canonical"/> - the single approved UK form of a word. Shown to learners and used to
/// grade; never an American spelling.</item>
/// <item><see cref="DuplicateKey"/> - two entries with the same key are the same Recall (a hyphen, a
/// space, an apostrophe, a letter case or an American spelling is not a second word).</item>
/// <item><see cref="NormaliseInput"/> / <see cref="Matches"/> - technical clean-up of what a learner
/// typed (keyboard hyphen glyphs, stray spaces). It never makes a second English spelling acceptable:
/// "colour" and "color" are different strings after it, and so are "beta-blockers" and "beta blockers".</item>
/// </list>
/// Drug names that the UK adopted as the international name (sulfasalazine, estradiol, furosemide) are
/// deliberately not touched, and so are US drug NAMES (acetaminophen, epinephrine, albuterol): those are a
/// different word, not a spelling, and a note such as "known as albuterol in North America" must stay true.
/// </summary>
public static class RecallCanonicalSpelling
{
    // ── Owner-approved forms ────────────────────────────────────────────────
    // The owner chose one site form where the source lists several (singular, plural, spaced,
    // hyphenated). Keys are <see cref="KeyOf"/> of the British text.
    private static readonly Dictionary<string, string> ApprovedForms = new(StringComparer.Ordinal)
    {
        // Singular and plural are one Recall: the owner standardised it to the hyphenated plural.
        ["betablocker"] = "beta-blockers",
        ["betablockers"] = "beta-blockers",
        // Standard dictionary forms where the imported lists disagreed (hyphen / space / joined); owner can change any of these.
        ["omega3"] = "omega-3",
        ["selfconfidence"] = "self-confidence",
        ["chickenpox"] = "chickenpox",
        ["dressmaking"] = "dressmaking",
        ["16mg"] = "16 mg",
    };

    /// <summary>Every approved site form, for the audit report.</summary>
    public static IReadOnlyCollection<string> ApprovedDisplayForms => ApprovedForms.Values.Distinct().ToArray();

    // ── Technical input normalisation (learner typing) ──────────────────────

    /// <summary>
    /// NFC, every Unicode hyphen/dash glyph to "-", every apostrophe glyph to "'", every space-like
    /// character to one space, invisible characters removed, runs of spaces collapsed, trimmed.
    /// Letters are never changed.
    /// </summary>
    public static string NormaliseInput(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Normalize(NormalizationForm.FormC))
        {
            switch (ch)
            {
                case '\u00AD': case '\u200B': case '\u200C': case '\u200D': case '\u2060': case '\uFEFF':
                    continue; // soft hyphen, zero-width characters: invisible, never part of a spelling
                case '\u2010': case '\u2011': case '\u2012': case '\u2013': case '\u2014': case '\u2015':
                case '\u2212': case '\uFE58': case '\uFE63': case '\uFF0D':
                    sb.Append('-');
                    break;
                case '\u2018': case '\u2019': case '\u201B': case '\u02BC': case '\u2032':
                    sb.Append('\'');
                    break;
                default:
                    sb.Append(char.IsWhiteSpace(ch) ? ' ' : ch);
                    break;
            }
        }

        return MultiSpace.Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>The one grading rule: same string after <see cref="NormaliseInput"/>, ignoring letter case.</summary>
    public static bool Matches(string? canonical, string? typed)
        => string.Equals(NormaliseInput(typed), NormaliseInput(canonical), StringComparison.OrdinalIgnoreCase);

    // ── Canonical British form + duplicate key ──────────────────────────────

    /// <summary>The approved UK form of <paramref name="term"/> (idempotent).</summary>
    public static string Canonical(string? term)
    {
        var text = NormaliseInput(term);
        if (text.Length == 0) return text;
        var british = ToBritish(text, skipMidSentenceCapitals: false);
        return ApprovedForms.TryGetValue(KeyOf(british), out var approved) ? approved : british;
    }

    /// <summary>Letters and digits of <see cref="Canonical"/>, lower-case, accents removed.</summary>
    public static string DuplicateKey(string? term) => KeyOf(Canonical(term));

    /// <summary>True when <paramref name="term"/> is not already its own canonical form (ignoring case).</summary>
    public static bool NeedsBritishFix(string? term)
        => !string.Equals(ToBritish(NormaliseInput(term), skipMidSentenceCapitals: false), NormaliseInput(term), StringComparison.Ordinal);

    internal static string KeyOf(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }

        return sb.ToString();
    }

    // ── Same word in another form (owner brief, 30 Nov 2026) ────────────────

    // Irregular plurals a spelling rule cannot find.
    private static readonly HashSet<(string, string)> IrregularPlurals =
    [
        ("tooth", "teeth"), ("foot", "feet"), ("man", "men"), ("woman", "women"), ("child", "children"),
        ("bacterium", "bacteria"), ("diagnosis", "diagnoses"), ("vertebra", "vertebrae"),
        ("knife", "knives"), ("calf", "calves"),
    ];

    /// <summary>
    /// True when two entries with DIFFERENT <see cref="DuplicateKey"/>s are still one word: singular and plural
    /// ("headache" / "headaches", "restless leg syndrome" / "restless legs syndrome"), or the same words apart from
    /// a leading article, an inner "the" / "or", brackets or apostrophes ("a chef" / "Chef", "Blood (slime) in
    /// stool" / "Blood or slime in stool"). A candidate only: nothing is merged without an admin choosing the pair,
    /// and typed answers are never affected (<see cref="Matches"/>).
    /// </summary>
    public static bool IsSameWordVariant(string? first, string? second)
        => IsSameWordVariant(VariantTokens(first), VariantTokens(second));

    /// <summary>The same test on <see cref="VariantTokens"/>, for comparing a whole word bank.</summary>
    internal static bool IsSameWordVariant(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return false;
        var joinedA = string.Concat(a);
        var joinedB = string.Concat(b);
        if (joinedA == joinedB || IsPlural(joinedA, joinedB) || IsPlural(joinedB, joinedA)) return true;
        return a.Count == b.Count && a.Zip(b).All(p => p.First == p.Second || IsPlural(p.First, p.Second) || IsPlural(p.Second, p.First));
    }

    /// <summary>True when <paramref name="plural"/> is the plural form of <paramref name="singular"/> (whole entry).</summary>
    public static bool IsPluralOf(string? singular, string? plural)
    {
        var a = VariantTokens(singular);
        var b = VariantTokens(plural);
        if (a.Count == 0 || b.Count == 0) return false;
        if (IsPlural(string.Concat(a), string.Concat(b))) return true;
        return a.Count == b.Count
               && a.Zip(b).Any(p => p.First != p.Second)
               && a.Zip(b).All(p => p.First == p.Second || IsPlural(p.First, p.Second));
    }

    /// <summary>The words compared for variants: canonical, lower case, without apostrophes, a leading article or an inner "the" / "or".</summary>
    internal static IReadOnlyList<string> VariantTokens(string? term)
    {
        var text = Canonical(term).ToLowerInvariant().Replace("'", string.Empty);
        var words = WordOrNumber.Matches(text).Select(m => m.Value).ToList();
        if (words.Count > 1 && words[0] is "a" or "an" or "the") words.RemoveAt(0);
        return words.Where((w, i) => !(w is "the" or "or" && i > 0 && i < words.Count - 1)).ToList();
    }

    private static bool IsPlural(string singular, string plural)
    {
        if (IrregularPlurals.Contains((singular, plural))) return true;
        if (singular.Length < 2) return false;
        if (plural == singular + "s") return true;
        if (plural == singular + "es" && EsPluralStem.IsMatch(singular)) return true;
        return singular.Length > 2 && singular[^1] == 'y' && !"aeiou".Contains(singular[^2]) && plural == singular[..^1] + "ies";
    }

    private static readonly Regex WordOrNumber = new("[a-z0-9]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex EsPluralStem = new("(s|x|z|ch|sh|o)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // ── American -> British ─────────────────────────────────────────────────

    /// <summary>
    /// Word-by-word American-to-British fold. <paramref name="skipMidSentenceCapitals"/> leaves a
    /// capitalised word that is not the first word alone (a surname such as "Gray" in free text).
    /// </summary>
    public static string ToBritish(string? text, bool skipMidSentenceCapitals)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return WordPattern.Replace(text, m =>
        {
            if (skipMidSentenceCapitals && m.Index > 0 && char.IsUpper(m.Value[0]) && !IsSentenceStart(text, m.Index))
                return m.Value;
            return BritishWord(m.Value);
        });
    }

    private static bool IsSentenceStart(string text, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c) || c == '"' || c == '\'' || c == '(' || c == '[') continue;
            return c is '.' or '!' or '?' or ':' or ';' or '\n';
        }

        return true;
    }

    private static string BritishWord(string word)
    {
        if (word.Length < 4) return word;
        var lower = word.ToLowerInvariant();
        if (Keep.Contains(lower)) return word;

        if (Exact.TryGetValue(lower, out var exact)) return Recase(word, exact);

        var ize = IzeRule.Match(lower);
        if (ize.Success)
        {
            var stem = ize.Groups[1].Value;
            // "capsize", "downsize", "oversize", "resize" are the noun "size", not -ize verbs.
            if (!stem.EndsWith('s') || SizeVerbStems.IsMatch(stem))
                return Recase(word, $"{stem}is{ize.Groups[2].Value}");
            return word;
        }

        foreach (var (pattern, replacement) in Rules)
        {
            if (!pattern.IsMatch(lower)) continue;
            return Recase(word, pattern.Replace(lower, replacement));
        }

        return word;
    }

    private static string Recase(string original, string replacement)
    {
        if (original.Length > 1 && original.All(char.IsUpper)) return replacement.ToUpperInvariant();
        if (char.IsUpper(original[0])) return char.ToUpperInvariant(replacement[0]) + replacement[1..];
        return replacement;
    }

    private static readonly Regex WordPattern = new("[A-Za-z]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MultiSpace = new(" {2,}", RegexOptions.Compiled);
    private static readonly Regex IzeRule = new(
        "^(.{3,}?)iz(e|es|ed|er|ers|ing|ation|ations|able)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SizeVerbStems = new(
        "(emphas|synthes|hypothes|metastas)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Words that look American to a pattern but are right in the UK.
    private static readonly HashSet<string> Keep = new(StringComparer.Ordinal)
    {
        "academia", "academias", "bohemia", "bohemias", "hematite",
    };

    // Whole-word replacements.
    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal)
    {
        ["center"] = "centre", ["centers"] = "centres", ["centered"] = "centred", ["centering"] = "centring",
        ["epicenter"] = "epicentre", ["fiber"] = "fibre", ["fibers"] = "fibres",
        ["liter"] = "litre", ["liters"] = "litres", ["theater"] = "theatre", ["theaters"] = "theatres",
        ["caliber"] = "calibre", ["gray"] = "grey", ["grays"] = "greys", ["grayish"] = "greyish",
        ["aging"] = "ageing", ["program"] = "programme", ["programs"] = "programmes",
        ["defense"] = "defence", ["defenses"] = "defences", ["offense"] = "offence", ["pretense"] = "pretence",
        ["jewelry"] = "jewellery", ["pajamas"] = "pyjamas", ["plow"] = "plough", ["aluminum"] = "aluminium",
        ["mold"] = "mould", ["molds"] = "moulds", ["moldy"] = "mouldy", ["mustache"] = "moustache",
        ["skeptic"] = "sceptic", ["skeptical"] = "sceptical", ["catalog"] = "catalogue", ["catalogs"] = "catalogues",
        ["dialog"] = "dialogue", ["analog"] = "analogue", ["enroll"] = "enrol", ["fulfill"] = "fulfil",
        ["fulfills"] = "fulfils", ["skillful"] = "skilful", ["cozy"] = "cosy", ["behavioral"] = "behavioural",
        ["ameba"] = "amoeba", ["amebic"] = "amoebic", ["amebiasis"] = "amoebiasis",
        ["feces"] = "faeces", ["fecal"] = "faecal", ["cecum"] = "caecum", ["cecal"] = "caecal",
    };

    // Pattern rules on the lower-case word; the first match wins.
    private static readonly (Regex Pattern, string Replacement)[] Rules =
    [
        R("^(lymph|papill|myx)?edema(s|tous)?$", "${1}oedema${2}"),
        R("^hemorrhag", "haemorrhag"),
        R("^hemorrhoid", "haemorrhoid"),
        R("^hemat", "haemat"),
        R("^hemo(globin|dialysis|philia|philiac|lysis|lytic|stasis|static|ptysis|thorax|peritoneum|dynamic|dynamics|filtration|chromatosis|cyte|cytes|poiesis|poietic|perfusion|concentration|culture|cultures)", "haemo${1}"),
        R("^pediatr", "paediatr"),
        R("^orthoped", "orthopaed"),
        R("^esophag", "oesophag"),
        R("^estrogen", "oestrogen"),
        R("^gyneco(log|mast)", "gynaeco${1}"),
        R("^anesthe", "anaesthe"),
        R("^(par|dys|hyper|hypo)esthes", "${1}aesthes"),
        R("^esthet", "aesthet"),
        R("^etiolog", "aetiolog"),
        R("^cesarean", "caesarean"),
        R("^celiac", "coeliac"),
        R("^maneuver(s)?$", "manoeuvre${1}"),
        R("^maneuver(ing|ed)$", "manoeuvr${1}"),
        R("^(.+)rrhea(s)?$", "${1}rrhoea${2}"),
        R("^(.+)pnea(s|ic)?$", "${1}pnoea${2}"),
        R("^(an|isch|glyc|hypoglyc|hyperglyc|leuk|septic|ur|hypox|lipid|tox|hypovol|hyperkal|hypokal|hyponatr|hypernatr|hypercalc|hypocalc|hyperlipid|hypercholesterol|bacter|vir|hyperem|polycyth)emic$", "${1}aemic"),
        R("^(.+?[^a])emi(a|as)$", "${1}aemi${2}"),
        R("^(col|behavi|tum|hum|od|vap|fav|flav|hon|neighb|rum|lab|harb|arm|vig|endeav|sav|parl)or(s|ed|ing|less|ful|able|ite|ites|er|ers|hood|ly)?$", "${1}our${2}"),
        R("^(milli|centi|kilo|deci|hecto|deca)meter(s)?$", "${1}metre${2}"),
        R("^(milli|centi|deci|micro|nano|kilo|deca|hecto)liter(s)?$", "${1}litre${2}"),
        R("^(analy|paraly|cataly|dialy|hydroly|electroly)z(e|es|ed|er|ers|ing)$", "${1}s${2}"),
    ];

    private static (Regex, string) R(string pattern, string replacement)
        => (new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant), replacement);
}

using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// The address class of the source-grounding guard (owner QA report "Writing marking and case-notes accuracy check",
/// 30 Nov 2026, Finding A, Nursing - Adam White). The grader told a candidate, as a Critical Content error and Top
/// priority #1, that "No home address appears anywhere" in the case notes and asked for "20 Leonard Street, Lakeside" to be
/// deleted from the Re: line, while the notes read "Address: 20 Leonard St, Lakeside". <see cref="WritingSourcePresenceEngine"/>
/// proves only dates and measurements, so the claim survived.
/// <para>
/// Same FAIL-SAFE contract as the engine: only a claim it can PROVE false is removed, and any doubt keeps the finding. The
/// proof: the message alleges that something is absent from, invented beside or unsupported by the notes (never an omission
/// from the letter), it is about an address, it says nothing is wrong, different or misspelt, and every number it names is
/// in the source; the quote is the candidate's own wording; the quote holds at least one street address (house number,
/// one to four name words, street type); every such address, with the town written right after it, appears in the case
/// notes or the task as the same words in the same order (street-type abbreviations aside: St = Street, Rd = Road ...); and
/// every other word and number of the quote is in the source too. A different house number, street name, street type or
/// town keeps the finding.
/// </para>
/// Pure: no I/O, no clock, no logging, never throws (any error means "keep the finding").
/// </summary>
internal static class WritingSourceAddress
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // One spelling per street type. Abbreviations that are also common clinical or title shorthand ("Dr", "Cr") are left
    // out on purpose: an address written that way is simply not proved, and the finding stays.
    private static readonly Dictionary<string, string> StreetTypes = new(StringComparer.Ordinal)
    {
        ["street"] = "street",
        ["st"] = "street",
        ["road"] = "road",
        ["rd"] = "road",
        ["avenue"] = "avenue",
        ["ave"] = "avenue",
        ["lane"] = "lane",
        ["ln"] = "lane",
        ["drive"] = "drive",
        ["close"] = "close",
        ["crescent"] = "crescent",
        ["cres"] = "crescent",
        ["court"] = "court",
        ["ct"] = "court",
        ["place"] = "place",
        ["pl"] = "place",
        ["terrace"] = "terrace",
        ["tce"] = "terrace",
        ["way"] = "way",
        ["boulevard"] = "boulevard",
        ["blvd"] = "boulevard",
        ["grove"] = "grove",
        ["parade"] = "parade",
        ["pde"] = "parade",
        ["highway"] = "highway",
        ["hwy"] = "highway",
        ["square"] = "square",
        ["sq"] = "square",
        ["gardens"] = "gardens",
        ["gdns"] = "gardens",
    };

    // A street address in the letter: a house number, one to four name words and a street type.
    private static readonly Regex StreetAddress = new(
        @"(?<![\w/])\d{1,5}[a-z]?\s+(?:[a-z][a-z'’.-]*\s+){1,4}?"
        + @"(?:street|st|road|rd|avenue|ave|lane|ln|drive|close|crescent|cres|court|ct|place|pl|terrace|tce|way|boulevard|blvd|grove|parade|pde|highway|hwy|square|sq|gardens|gdns)\b\.?",
        Opts);

    // The town written right after the street ("..., Lakeside"): up to three capitalised words. Case-sensitive on purpose.
    private static readonly Regex Town = new(
        @"^\s*,?\s*(?<town>\p{Lu}[\p{L}'’-]*(?:[ \t]+\p{Lu}[\p{L}'’-]*){0,2})",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // The message is about an address.
    private static readonly Regex AddressTopic = new(
        @"\b(?:address(?:es)?|street|road|avenue|residen\w*|lives\s+at|living\s+at|home\s+location)\b", Opts);

    // The message says the address is WRONG rather than absent: a real error, never touched here.
    private static readonly Regex Contradiction = new(
        @"\b(?:wrong\w*|incorrect\w*|differ\w*|misspel\w*|mis-?typed|typo\w*|contradict\w*|mismatch\w*|does\s+not\s+match|inaccura\w*|changed|altered)\b",
        Opts);

    private static readonly Regex NonAlphanumeric = new(@"[^a-z0-9]+", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Number = new(@"\d+", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Words a Re: line or an address sentence uses around the facts; they never need to be in the notes.
    private static readonly HashSet<string> Neutral = new(
        ("re regarding about patient mr mrs ms miss mx dear the a an of and at in on to from for with who is was has had "
        + "his her he she him they their lives living resides residing resident home address aged age dob date birth born "
        + "years year old yo").Split(' '),
        StringComparer.Ordinal);

    /// <summary>
    /// True when <paramref name="message"/> says an address is absent from, invented beside or unsupported by the case
    /// notes AND every address in <paramref name="quote"/> is in the case notes or the task (see the class summary).
    /// <paramref name="evidence"/> is the matching source text, for admin notes and the reviewer prompt only.
    /// </summary>
    internal static bool IsFalseAbsenceClaim(
        string? quote,
        string? message,
        string? letter,
        string? caseNotes,
        string? task,
        out string evidence)
    {
        evidence = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(message) || string.IsNullOrWhiteSpace(quote) || string.IsNullOrWhiteSpace(letter)) return false;
            if (!WritingSourcePresenceEngine.AllegesAbsence(message)) return false;
            if (!AddressTopic.IsMatch(message) || Contradiction.IsMatch(message)) return false;
            if (!WritingLetterQuote.IsInLetter(letter, quote)) return false;

            var source = Canon((caseNotes ?? string.Empty) + "\n" + (task ?? string.Empty));
            if (source.Trim().Length == 0) return false;
            var sourceTokens = new HashSet<string>(source.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

            // Every number the message names must be in the source ("house number 22 is not in the notes" over a 20).
            foreach (Match n in Number.Matches(message))
            {
                if (!sourceTokens.Contains(n.Value)) return false;
            }

            var addresses = StreetAddress.Matches(quote);
            if (addresses.Count == 0) return false;

            var proofs = new List<string>();
            foreach (Match address in addresses)
            {
                var written = address.Value;
                var town = Town.Match(quote[(address.Index + address.Length)..]);
                if (town.Success) written += " " + town.Groups["town"].Value;

                var wanted = Canon(written);
                if (wanted.Trim().Length == 0 || !source.Contains(wanted, StringComparison.Ordinal)) return false;
                proofs.Add(wanted.Trim());
            }

            // Every other word and number of the quote is in the source too: an unexplained word (another fact, a relative,
            // a new detail) means the claim may be about something else, so the finding stays.
            foreach (var token in Canon(quote).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Neutral.Contains(token)) continue;
                if (!sourceTokens.Contains(token)) return false;
            }

            var joined = "address in source: " + string.Join(" | ", proofs);
            evidence = joined.Length > 200 ? joined[..200] : joined;
            return true;
        }
        catch (Exception)
        {
            evidence = string.Empty;
            return false;
        }
    }

    /// <summary>Lower-case words and numbers only, apostrophes dropped, one spelling per street type, padded with one
    /// space at each end so a padded phrase matches whole words only.</summary>
    private static string Canon(string text)
    {
        var s = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant()
            .Replace("’", string.Empty, StringComparison.Ordinal)
            .Replace("'", string.Empty, StringComparison.Ordinal);
        s = NonAlphanumeric.Replace(s, " ");
        var tokens = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => StreetTypes.TryGetValue(t, out var canonical) ? canonical : t);
        return " " + string.Join(' ', tokens) + " ";
    }
}

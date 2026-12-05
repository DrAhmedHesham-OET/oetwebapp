using System.Globalization;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>One urgent problem the case notes record that the letter refers on too late. <see cref="FramedAsLapse"/> = the notes or the task already
/// present the delay as a lapse (the letter can then still be correct, but a clinician must confirm it).</summary>
public sealed record AiccWrUrgentDelay(int Line, string Term, DateOnly ProblemDate, DateOnly LetterDate, int WorkingDays, bool FramedAsLapse, string Text = "");

/// <summary>W-02 (owner brief 5 Dec 2026, the Pellow regression): an urgent problem recorded in the notes (for example an active diabetic foot ulcer on
/// 26 Feb) and a referral letter dated much later (12 Mar, 14 days) make the case clinically unsafe unless the timeline, urgency or service is corrected
/// or the delay is framed as a prior lapse. Pure: the terms, the allowed working days and the reference text are admin tunables, and no guideline detail
/// is invented here. A clinician decides; the finding only makes sure nobody approves the case without that decision.</summary>
public static class AiccWrClinicalTimeline
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // A healed or historical problem is not an active one.
    private static readonly Regex Historical = new(@"\b(?:healed|history of|h/o|previous(?:ly)?|resolved|old)\b", Opts, Timeout);

    // A date of birth is not the date of a clinical event, so it never becomes the date of the lines below it.
    private static readonly Regex BirthDate = new(@"\b(?:DOB|D\.O\.B\.?|date of birth|born)\b", Opts, Timeout);

    // Wording that presents a late referral as a lapse rather than as good practice.
    private static readonly Regex Lapse = new(
        @"\b(?:delay(?:ed)?|lapse|not (?:been )?referred|should have been referred|missed referral|overdue|late referral)\b", Opts, Timeout);

    /// <summary>The urgent problems the notes record more than <paramref name="maxWorkingDays"/> working days before the letter date. Each term is reported
    /// once, at the first line that records it with a date (the line's own date, or the last date written above it). Empty when the letter date or the
    /// problem date is unknown.</summary>
    public static IReadOnlyList<AiccWrUrgentDelay> Find(
        IReadOnlyList<AiccWrNote> notes, string? letterDateText, string? taskText, IReadOnlyList<string> terms, int maxWorkingDays)
    {
        var found = new List<AiccWrUrgentDelay>();
        if (notes.Count == 0 || terms.Count == 0) return found;
        if (FirstDate(letterDateText, null) is not { } letterDate) return found;

        bool framed;
        try
        {
            framed = Lapse.IsMatch(taskText ?? string.Empty) || notes.Any(n => Lapse.IsMatch(n.Text));
        }
        catch (RegexMatchTimeoutException)
        {
            framed = false;
        }

        DateOnly? current = null;
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reportedDates = new HashSet<DateOnly>();
        foreach (var note in notes)
        {
            var own = IsBirthDateLine(note.Text) ? null : FirstDate(note.Text, letterDate);
            if (own is not null) current = own;
            if (note.IsHeading || current is not { } problemDate) continue;

            var term = terms.FirstOrDefault(t => Mentions(note.Text, t));
            // One finding per term and per dated entry: two lines of the same consultation describe one problem.
            if (term is null || reported.Contains(term) || reportedDates.Contains(problemDate)) continue;
            bool historical;
            try
            {
                historical = Historical.IsMatch(note.Text);
            }
            catch (RegexMatchTimeoutException)
            {
                historical = false;
            }

            // A problem dated more than a year before the letter is history, not the episode this letter is about.
            if (historical || problemDate > letterDate || letterDate.DayNumber - problemDate.DayNumber > 365) continue;
            var days = WorkingDaysBetween(problemDate, letterDate);
            if (days <= maxWorkingDays) continue;
            reported.Add(term);
            reportedDates.Add(problemDate);
            found.Add(new AiccWrUrgentDelay(note.N, term, problemDate, letterDate, days, framed, note.Text.Trim()));
        }

        return found;
    }

    /// <summary>A term is a phrase ("foot ulcer") or words joined by '+' that must all be on the line ("ulcer+metatarsal": the real Pellow notes say
    /// "superficial ulcer over R 1st metatarsal head", never "foot ulcer").</summary>
    public static bool Mentions(string text, string term)
    {
        var parts = term.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 && parts.All(p => StartsWord(text, p));
    }

    // A part must start a word: "sole" is not found in "isolated", while "soles", "toes" and "metatarsals" still match.
    private static bool StartsWord(string text, string part)
    {
        for (var i = text.IndexOf(part, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.OrdinalIgnoreCase))
            if (i == 0 || !char.IsLetter(text[i - 1])) return true;
        return false;
    }

    private static bool IsBirthDateLine(string text)
    {
        try
        {
            return BirthDate.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>Weekdays after <paramref name="from"/> up to and including <paramref name="to"/> (26 Feb to 12 Mar 2026 = 10).</summary>
    public static int WorkingDaysBetween(DateOnly from, DateOnly to)
    {
        var days = 0;
        for (var d = from.AddDays(1); d <= to; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) days++;
        return days;
    }

    /// <summary>The first date written in a text. A date with no year takes the year of <paramref name="near"/> (the year before when that would put it
    /// after <paramref name="near"/>). Null when there is no date, no year can be inferred, or the date does not exist.</summary>
    public static DateOnly? FirstDate(string? text, DateOnly? near)
    {
        // The fact skeleton stores its letter date as yyyy-MM-dd.
        if (DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)) return iso;
        var dates = AiccWrQuantities.Dates(text);
        if (dates.Count == 0) return null;
        var d = dates[0];
        var year = d.Year ?? near?.Year;
        if (year is null) return null;
        if (!TryMake(year.Value, d.Month, d.Day, out var date)) return null;
        if (d.Year is null && near is { } n && date > n && TryMake(year.Value - 1, d.Month, d.Day, out var earlier)) date = earlier;
        return date;
    }

    private static bool TryMake(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year is < 1 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
        date = new DateOnly(year, month, day);
        return true;
    }

    /// <summary>The finding's text: the dates, the gap, the configured reference and what a person must do. The reference is the admin's text, never a
    /// guideline detail made up here.</summary>
    public static string Message(AiccWrUrgentDelay d, int maxWorkingDays, string reference)
    {
        var problem = d.ProblemDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        var letter = d.LetterDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        // Quote the line's own words, not the configured term ("ulcer+metatarsal" is a search rule, not what the notes say).
        var said = string.IsNullOrWhiteSpace(d.Text) ? $"'{d.Term}'" : $"\"{(d.Text.Length <= 110 ? d.Text : d.Text[..110].TrimEnd() + "...")}\"";
        var head = $"Clinical safety: case-note line {d.Line} records {said} on {problem}, but the letter is dated {letter}, {d.WorkingDays} working days later "
                   + $"(the setting allows {maxWorkingDays}).";
        var refText = string.IsNullOrWhiteSpace(reference) ? string.Empty : " Reference to confirm: " + reference.Trim();
        return d.FramedAsLapse
            ? head + " The notes or task present the delay as a lapse; a clinician must still confirm the urgency, the receiving service and the reference." + refText
              + " Record the clinician's decision and the reference when you resolve this finding."
            : head + " Correct the timeline, the urgency or the receiving service, or frame the delay as a prior lapse in the notes, and have a clinician review it." + refText
              + " The version cannot be approved until a person records the clinician's decision and the reference on this finding.";
    }
}

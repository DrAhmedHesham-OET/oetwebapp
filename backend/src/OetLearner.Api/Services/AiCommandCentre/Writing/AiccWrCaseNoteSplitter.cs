using System.Text.RegularExpressions;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrCaseNoteSplit(string TaskText, IReadOnlyList<string> NoteLines, IReadOnlyList<string> Warnings);

/// <summary>
/// Pure: splits the text read from an OET case-notes page into the writing task (the instruction that says who to write to and why) and the numbered
/// case-note lines, so the owner uploads ONE document and both boxes fill in. The split is a best effort on wording ("Writing task", "Using the
/// information in the case notes ..."); whatever it finds is shown for the owner to correct, and it never invents text that is not in the document.
/// </summary>
public static class AiccWrCaseNoteSplitter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    // The line that opens the task: an explicit heading, or the standard first sentence of every OET task.
    private static readonly Regex TaskStart = new(
        @"^\s*(?:writing task\s*[:\-]?|task\s*:|using the information in the case notes|use the information in the case notes|write a letter (?:to|of)\b|you (?:are|work)\b.*\bwrite a letter\b)",
        Opts, Timeout);

    // A section heading that ends the task and starts the notes (some papers print the task first).
    private static readonly Regex NotesHeading = new(@"^\s*(?:case notes?|notes?|patient notes?|medical notes?)\s*[:\-]?\s*$", Opts, Timeout);

    // Printed page furniture that is neither a case note nor part of the task.
    private static readonly Regex Furniture = new(
        @"^\s*(?:writing sub-?test|writing|time allowed.*|read the case notes.*|candidate'?s? (?:name|number).*|page \d+(?: of \d+)?|oet\b.*|occupational english test.*)\s*[:\-]?\s*$",
        Opts, Timeout);

    // A date standing alone on a line is an encounter header ("12/03/2024", "12 March 2024:", "March 2024", "2024-03-12"), not a patient fact.
    private const string Month = @"(?:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\.?";

    private static readonly Regex DateOnlyLine = new(
        @"^\(?(?:\d{1,2}[./-]\d{1,2}[./-]\d{2,4}|\d{4}-\d{1,2}-\d{1,2}|\d{1,2}(?:st|nd|rd|th)?\s+" + Month + @",?\s+\d{2,4}|" + Month + @"\s+\d{1,2}(?:st|nd|rd|th)?,?\s+\d{4}|" + Month + @"\s+\d{4})\)?\s*[:\-]?$",
        Opts, Timeout);

    /// <summary>Whether a case-note line is a section heading rather than a patient fact. Deliberately narrow, so a fact is never hidden from the relevance
    /// checks: (1) a short line (at most 60 characters and 6 words) that ends in a colon with nothing after it and holds no digit ("Past medical history:"),
    /// or (2) a line that is only a date (an encounter header). Anything else is a fact. Pure.</summary>
    public static bool IsHeading(string? line)
    {
        var text = (line ?? string.Empty).Trim();
        if (text.Length < 2 || text.Length > 60) return false;
        try
        {
            if (DateOnlyLine.IsMatch(text)) return true;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        if (!text.EndsWith(':')) return false;
        var label = text[..^1].Trim();
        if (label.Length == 0 || label.Contains(':') || label.Any(char.IsDigit)) return false;
        return label.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 6;
    }

    private static string CleanLine(string raw)
    {
        var line = raw.Trim();
        if (line.StartsWith('|')) line = line.Trim('|').Replace(" | ", "  ").Replace("|", " ");
        line = line.Replace("**", string.Empty).Replace("__", string.Empty).Replace("`", string.Empty);
        line = Regex.Replace(line, @"^#+\s*", string.Empty, RegexOptions.CultureInvariant, Timeout);
        // Markdown table separator rows ("---|---") carry no text.
        if (Regex.IsMatch(line, @"^[\s\-:|]+$", RegexOptions.CultureInvariant, Timeout)) return string.Empty;
        return line.Trim();
    }

    public static AiccWrCaseNoteSplit Split(string? text)
    {
        var warnings = new List<string>();
        var lines = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(CleanLine).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return new AiccWrCaseNoteSplit(string.Empty, [], ["No readable text was found in the case-notes file."]);

        var taskIndex = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (TaskStart.IsMatch(lines[i]))
            {
                taskIndex = i;
                break;
            }
        }

        var task = new List<string>();
        var notes = new List<string>();
        if (taskIndex < 0)
        {
            notes.AddRange(lines);
            warnings.Add("No writing task was recognised in the file, so every line was treated as a case note. Type or paste the task in the task box.");
        }
        else
        {
            // Lines before the task are notes; the task runs until a notes heading (if the paper prints the task first) or to the end.
            notes.AddRange(lines.Take(taskIndex));
            var j = taskIndex;
            for (; j < lines.Count; j++)
            {
                if (j > taskIndex && NotesHeading.IsMatch(lines[j])) break;
                task.Add(lines[j]);
            }

            notes.AddRange(lines.Skip(j));
        }

        var parsed = AiccWrCaseNoteParser.Parse(string.Join('\n', notes.Where(n => !Furniture.IsMatch(n) && !NotesHeading.IsMatch(n))), false, Tunables.AiccWrMaxCaseNotes.Value);
        warnings.AddRange(parsed.Warnings);
        var taskText = string.Join(' ', task).Trim();
        if (taskText.Length == 0 && taskIndex >= 0) warnings.Add("The writing task heading was found but no task text followed it.");
        return new AiccWrCaseNoteSplit(taskText, parsed.Lines.Select(l => l.Text).ToList(), warnings.Distinct().ToList());
    }
}

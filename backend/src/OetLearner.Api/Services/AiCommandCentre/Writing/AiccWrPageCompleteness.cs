using System.Globalization;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>
/// Free checks of one handwritten page the vision reader returned (owner brief 5 Dec 2026, W-05). They read only the line positions the reader gave
/// (<see cref="PaperReadLine.Box"/>: [ymin, xmin, ymax, xmax] on a 0-1000 grid) and the line text, so nothing is sent or paid for. Each note is a reason to look
/// at the photo again, never a correction: the administrator still checks the transcript. Checks across pages (a page that ends mid-sentence, a last page
/// with no closing, the printed page order) are made in the page where every page is at hand.
/// </summary>
public static class AiccWrPageCompleteness
{
    public const string SkippedLines = "possible skipped lines";
    public const string TruncatedLine = "possible truncated line";

    /// <summary>The checks with the admin's thresholds (Tunables: Page check ...).</summary>
    public static IReadOnlyList<string> ForLines(IReadOnlyList<PaperReadLine>? lines)
        => ForLines(lines, Tunables.AiccWrCompletenessGapMultiple.Value, Tunables.AiccWrCompletenessWideLineShare.Value, Tunables.AiccWrCompletenessWideLineMinWords.Value);

    /// <param name="gapMultiple">A line-to-line distance above this many times the page's median line spacing is a possible skip.</param>
    /// <param name="wideShare">A line wider than this share of the page (0 to 1) ...</param>
    /// <param name="minWords">... with fewer words than this is a possible truncated line.</param>
    public static IReadOnlyList<string> ForLines(IReadOnlyList<PaperReadLine>? lines, double gapMultiple, double wideShare, int minWords)
    {
        var notes = new List<string>();
        if (lines is null || lines.Count == 0) return notes;
        var inv = CultureInfo.InvariantCulture;
        // Printed booklet lines are not the candidate's writing. A line without a usable box cannot be placed.
        var hand = lines
            .Where(l => l.Origin != "printed" && l.Box is { Length: 4 } b && b[2] > b[0] && b[3] > b[1])
            .OrderBy(l => l.Box![0])
            .ToList();

        // Skipped lines: the top-to-top distance of consecutive lines against the page's usual spacing (the median). Three distances at least, so one
        // short page cannot set the norm.
        var pitches = new List<(int Index, int Pitch)>();
        for (var i = 1; i < hand.Count; i++)
        {
            var pitch = hand[i].Box![0] - hand[i - 1].Box![0];
            if (pitch > 0) pitches.Add((i, pitch));
        }

        if (pitches.Count >= 3)
        {
            var sorted = pitches.Select(p => p.Pitch).OrderBy(p => p).ToList();
            var mid = sorted.Count / 2;
            var median = sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
            if (median > 0)
            {
                foreach (var (index, pitch) in pitches)
                {
                    if (pitch <= gapMultiple * median) continue;
                    notes.Add(SkippedLines + ": the space before \"" + Clip(hand[index].Text) + "\" is " + (pitch / median).ToString("0.#", inv)
                              + " times the usual line spacing. Check the photo for a line the reader missed.");
                }
            }
        }

        // Truncated lines: a line that runs across most of the page but was read as a word or two.
        foreach (var line in hand)
        {
            var box = line.Box!;
            var share = (box[3] - box[1]) / 1000.0;
            var words = (line.Text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            if (share <= wideShare || words >= minWords) continue;
            notes.Add(TruncatedLine + ": \"" + Clip(line.Text) + "\" spans " + Math.Round(share * 100).ToString(inv) + "% of the page width but was read as "
                      + words.ToString(inv) + " word(s). Check the photo for words the reader missed.");
        }

        return notes;
    }

    private static string Clip(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        return value.Length <= 40 ? value : value[..40] + "...";
    }
}

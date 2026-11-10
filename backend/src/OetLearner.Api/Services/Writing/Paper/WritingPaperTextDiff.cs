namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Word-level difference between the transcript the reads produced and the text a candidate submits when they check or
/// correct it (owner decisions 10 Nov 2026). It bounds how much a candidate may change (a misreading is corrected, the
/// letter is never rewritten) and names each change, so the photo check confirms exactly those places. Pure.
/// </summary>
public static class WritingPaperTextDiff
{
    /// <summary>One changed place: <paramref name="Before"/> was replaced by <paramref name="After"/> (either may be empty).</summary>
    public sealed record Change(string Before, string After);

    /// <param name="ChangedWords">Sum over the changes of the longer side's word count.</param>
    /// <param name="ChangedPercent">ChangedWords as a share of the original's words (rounded up).</param>
    /// <param name="TooLong">The texts are too long to compare (treated as a rewrite).</param>
    public sealed record Result(IReadOnlyList<Change> Changes, int ChangedWords, int ChangedPercent, bool TooLong);

    // A Writing letter is 180-200 words; 1,500 bounds the comparison table at about 9 MB.
    private const int MaxWords = 1500;

    private static string[] Words(string? text)
        => (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    // Punctuation glued to a word is part of it ("medications." vs "medications"), but a candidate who only fixes case or a
    // stray mark still counts as a change: comparison is exact.
    public static Result Compare(string? original, string? edited)
    {
        var a = Words(original);
        var b = Words(edited);
        if (a.Length > MaxWords || b.Length > MaxWords)
        {
            return new Result([], Math.Max(a.Length, b.Length), 100, true);
        }

        // Longest common subsequence on words (letters are a few hundred words, so the table stays small).
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var changes = new List<Change>();
        var before = new List<string>();
        var after = new List<string>();
        var changed = 0;

        void Flush()
        {
            if (before.Count == 0 && after.Count == 0) return;
            changes.Add(new Change(string.Join(' ', before), string.Join(' ', after)));
            changed += Math.Max(before.Count, after.Count);
            before.Clear();
            after.Clear();
        }

        int x = 0, y = 0;
        while (x < a.Length && y < b.Length)
        {
            if (a[x] == b[y])
            {
                Flush();
                x++;
                y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                before.Add(a[x++]);
            }
            else
            {
                after.Add(b[y++]);
            }
        }
        while (x < a.Length) before.Add(a[x++]);
        while (y < b.Length) after.Add(b[y++]);
        Flush();

        var percent = a.Length == 0
            ? (changed > 0 ? 100 : 0)
            : (int)Math.Ceiling(changed * 100.0 / a.Length);
        return new Result(changes, changed, Math.Min(100, percent), false);
    }
}

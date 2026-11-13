namespace OetLearner.Api.Services.AiCommandCentre.Knowledge;

/// <summary>One line of a version comparison. <c>Op</c> is same, add, del or gap (a gap stands for a run of unchanged lines that is not shown).</summary>
public sealed record AiccKbDiffLine(string Op, string Text, int? OldLine, int? NewLine);

public sealed record AiccKbDiffResult(int Added, int Removed, int Unchanged, bool Approximate, IReadOnlyList<AiccKbDiffLine> Lines);

/// <summary>Pure line-by-line comparison of two texts (longest common subsequence), used to compare knowledge versions and show exactly what a
/// new version changed before it is approved. Pure so the on-demand self-check can drive it without a database.</summary>
public static class AiccKbDiff
{
    /// <summary>Above this many line pairs the exact comparison is replaced by a set comparison (flagged Approximate) so one huge document cannot stall a request.</summary>
    private const int MaxCells = 4_000_000;

    /// <summary>Unchanged lines kept on each side of a change.</summary>
    private const int Context = 3;

    private static string[] Split(string? text)
        => string.IsNullOrEmpty(text) ? Array.Empty<string>() : text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    public static AiccKbDiffResult Lines(string? before, string? after)
    {
        var a = Split(before);
        var b = Split(after);
        var ops = (long)a.Length * b.Length > MaxCells ? ApproximateOps(a, b) : ExactOps(a, b);
        var approximate = (long)a.Length * b.Length > MaxCells;

        var added = ops.Count(o => o.Op == "add");
        var removed = ops.Count(o => o.Op == "del");
        var unchanged = ops.Count(o => o.Op == "same");

        // Keep only the changes and a little context; fold each long run of unchanged lines into one gap line.
        var keep = new bool[ops.Count];
        for (var i = 0; i < ops.Count; i++)
        {
            if (ops[i].Op == "same") continue;
            var low = Math.Max(0, i - Context);
            var high = Math.Min(ops.Count - 1, i + Context);
            for (var k = low; k <= high; k++) keep[k] = true;
        }

        var shown = new List<AiccKbDiffLine>();
        var skipped = 0;
        for (var i = 0; i < ops.Count; i++)
        {
            if (keep[i])
            {
                if (skipped > 0)
                {
                    shown.Add(new AiccKbDiffLine("gap", $"{skipped} unchanged line(s)", null, null));
                    skipped = 0;
                }

                shown.Add(ops[i]);
            }
            else
            {
                skipped++;
            }
        }

        if (skipped > 0) shown.Add(new AiccKbDiffLine("gap", $"{skipped} unchanged line(s)", null, null));
        return new AiccKbDiffResult(added, removed, unchanged, approximate, shown);
    }

    private static List<AiccKbDiffLine> ExactOps(string[] a, string[] b)
    {
        var n = a.Length;
        var m = b.Length;
        // lcs[i, j] = length of the longest common subsequence of a[i..] and b[j..].
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = string.Equals(a[i], b[j], StringComparison.Ordinal) ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var ops = new List<AiccKbDiffLine>();
        var x = 0;
        var y = 0;
        while (x < n && y < m)
        {
            if (string.Equals(a[x], b[y], StringComparison.Ordinal))
            {
                ops.Add(new AiccKbDiffLine("same", a[x], x + 1, y + 1));
                x++;
                y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                ops.Add(new AiccKbDiffLine("del", a[x], x + 1, null));
                x++;
            }
            else
            {
                ops.Add(new AiccKbDiffLine("add", b[y], null, y + 1));
                y++;
            }
        }

        while (x < n)
        {
            ops.Add(new AiccKbDiffLine("del", a[x], x + 1, null));
            x++;
        }

        while (y < m)
        {
            ops.Add(new AiccKbDiffLine("add", b[y], null, y + 1));
            y++;
        }

        return ops;
    }

    private static List<AiccKbDiffLine> ApproximateOps(string[] a, string[] b)
    {
        var inA = new HashSet<string>(a, StringComparer.Ordinal);
        var inB = new HashSet<string>(b, StringComparer.Ordinal);
        var ops = new List<AiccKbDiffLine>();
        for (var i = 0; i < a.Length; i++)
            ops.Add(new AiccKbDiffLine(inB.Contains(a[i]) ? "same" : "del", a[i], i + 1, null));
        for (var j = 0; j < b.Length; j++)
            if (!inA.Contains(b[j])) ops.Add(new AiccKbDiffLine("add", b[j], null, j + 1));
        return ops;
    }
}

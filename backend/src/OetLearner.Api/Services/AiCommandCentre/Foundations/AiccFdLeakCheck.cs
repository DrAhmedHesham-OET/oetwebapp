namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

/// <summary>Thresholds of the deterministic leakage heuristics (admin tunables; the defaults here are used by the pure self-check).</summary>
public sealed record AiccFdLeakSettings(int LongestMarginPercent, int PositionRun)
{
    public static readonly AiccFdLeakSettings Default = new(25, 4);
}

public sealed record AiccFdLeakItem(string ItemId, string Stem, IReadOnlyList<AiccFdOption> Options, string Key);

public sealed record AiccFdLeakSignal(string ItemId, string Code, string Detail);

/// <summary>
/// Cheap, deterministic question-only leakage evidence (READ-05 and READ-BASE-05): patterns that let a multiple-choice item be answered without the source.
/// These are GENERIC heuristics about test-item construction, not an exam rule, and each one is only a signal for a person or for the question-only solver:
/// a signal never proves leakage and never blocks anything on its own. Pure, so the on-demand self-check can drive it without a database.
/// </summary>
public static class AiccFdLeakCheck
{
    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "which", "their", "there", "about", "being", "these", "those", "would", "could", "should", "other", "after", "before", "where", "while",
        "because", "between", "through", "during", "following", "according", "statement", "stated", "states", "mentioned", "described",
    };

    private static readonly HashSet<string> Hedges = new(StringComparer.Ordinal)
    {
        "may", "might", "can", "could", "sometimes", "often", "usually", "generally", "typically", "likely", "possibly", "tends", "some",
    };

    private static readonly HashSet<string> Absolutes = new(StringComparer.Ordinal)
    {
        "always", "never", "only", "all", "none", "must", "completely", "entirely", "every", "nothing", "impossible", "guaranteed",
    };

    private static List<string> Words(string text)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (char.IsLetter(c)) current.Append(char.ToLowerInvariant(c));
            else if (current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0) words.Add(current.ToString());
        return words;
    }

    private static HashSet<string> ContentWords(string text)
        => Words(text).Where(w => w.Length >= 5 && !Stopwords.Contains(w)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Signals for one multiple-choice item.</summary>
    public static IReadOnlyList<AiccFdLeakSignal> CheckItem(AiccFdLeakItem item, AiccFdLeakSettings settings)
    {
        var signals = new List<AiccFdLeakSignal>();
        var options = item.Options;
        var key = options.FirstOrDefault(o => string.Equals(o.Id, item.Key, StringComparison.Ordinal));
        if (options.Count < 3 || key is null) return signals;
        var others = options.Where(o => !ReferenceEquals(o, key)).ToList();

        // 1. The correct option is clearly the longest.
        var longestOther = others.Max(o => o.Text.Length);
        if (key.Text.Length > longestOther && (key.Text.Length - longestOther) * 100 >= (long)longestOther * Math.Max(1, settings.LongestMarginPercent))
            signals.Add(new AiccFdLeakSignal(item.ItemId, "key_is_longest",
                $"The correct option is the longest ({key.Text.Length} characters against {longestOther} for the next longest)."));

        // 2. The correct option echoes more of the question's own wording than any other option.
        var stemWords = ContentWords(item.Stem);
        int Overlap(string text) => ContentWords(text).Count(stemWords.Contains);
        var keyOverlap = Overlap(key.Text);
        var otherOverlap = others.Max(o => Overlap(o.Text));
        if (keyOverlap >= 1 && keyOverlap > otherOverlap)
            signals.Add(new AiccFdLeakSignal(item.ItemId, "key_echoes_stem",
                $"The correct option repeats {keyOverlap} content word(s) from the question; no other option repeats as many ({otherOverlap})."));

        // 3. Only the correct option is hedged, or only the distractors are absolute.
        bool Has(string text, HashSet<string> set) => Words(text).Any(set.Contains);
        if (Has(key.Text, Hedges) && others.All(o => !Has(o.Text, Hedges)))
            signals.Add(new AiccFdLeakSignal(item.ItemId, "key_only_qualified", "Only the correct option is qualified (for example 'may' or 'often'); the others are not."));
        if (!Has(key.Text, Absolutes) && others.Count(o => Has(o.Text, Absolutes)) >= 2)
            signals.Add(new AiccFdLeakSignal(item.ItemId, "distractors_absolute", "At least two distractors use an absolute word (for example 'always' or 'never') and the correct option does not."));

        return signals;
    }

    /// <summary>Signals for a whole exam: every item's signals, plus a run of the correct answer sitting in the same option position.</summary>
    public static IReadOnlyList<AiccFdLeakSignal> CheckExam(IReadOnlyList<AiccFdLeakItem> items, AiccFdLeakSettings settings)
    {
        var signals = new List<AiccFdLeakSignal>();
        foreach (var item in items) signals.AddRange(CheckItem(item, settings));

        var run = Math.Max(2, settings.PositionRun);
        var positions = items.Select(i => i.Options.ToList().FindIndex(o => string.Equals(o.Id, i.Key, StringComparison.Ordinal))).ToList();
        var start = 0;
        while (start < items.Count)
        {
            var end = start;
            while (end + 1 < items.Count && positions[end + 1] == positions[start] && positions[start] >= 0) end++;
            var length = end - start + 1;
            if (length >= run && positions[start] >= 0)
                signals.Add(new AiccFdLeakSignal(items[start].ItemId, "answer_position_run",
                    $"The correct answer is option position {positions[start] + 1} in {length} consecutive items starting here."));
            start = end + 1;
        }

        return signals;
    }

    /// <summary>The multiple-choice items of a Reading exam, in document order.</summary>
    public static IReadOnlyList<AiccFdLeakItem> ItemsOf(AiccFdReadingExam exam)
        => (exam.Parts ?? []).Where(p => p is not null).SelectMany(p => p.Questions ?? [])
            .Where(q => q is not null && q.Type == AiccFdConstants.TypeChoice && q.Options is { Count: >= 2 } && q.Options.All(o => o is not null))
            .Select(q => new AiccFdLeakItem(q.ItemId ?? "", q.Stem ?? "", q.Options!, q.Key ?? "")).ToList();

    /// <summary>The multiple-choice items of a Listening exam, in document order.</summary>
    public static IReadOnlyList<AiccFdLeakItem> ItemsOf(AiccFdListeningExam exam)
        => (exam.Parts ?? []).Where(p => p is not null).SelectMany(p => p.Items ?? [])
            .Where(q => q is not null && q.Type == AiccFdConstants.TypeChoice && q.Options is { Count: >= 2 } && q.Options.All(o => o is not null))
            .Select(q => new AiccFdLeakItem(q.ItemId ?? "", q.Stem ?? "", q.Options!, q.Key ?? "")).ToList();
}

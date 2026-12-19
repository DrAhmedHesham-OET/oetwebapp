using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OetLearner.Api.Services.TunableConfig;
using static OetLearner.Api.Services.AiCommandCentre.ReadingFactory.AiccRdText;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

/// <summary>
/// Ways a candidate could answer without the text: key letter runs and repeats, the key standing out by length, hedging, negation or borrowed
/// wording, negative stems and evidence that always sits in the same place. Every finding is a HOLD for the editor to judge, never a FAIL, and
/// nothing here balances or changes a key. Question numbers only are reported.
/// </summary>
public static class AiccRdPatterns
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);
    private static readonly Regex Word = new(@"[\p{L}\p{N}]+(?:'\p{L}+)?", RegexOptions.None, Limit);
    private static readonly Regex Hedge = new(@"\b(may|might|can|could|often|usually|mainly|partly|some|in part|under certain conditions|only when)\b",
        RegexOptions.None, Limit);
    private static readonly Regex Negation = new(@"\b(not|no|never|without|cannot|avoid(s|ed|ing)?)\b|n't\b", RegexOptions.None, Limit);
    private static readonly Regex NegativeStem = new(@"\b(NOT|EXCEPT)\b|(?i:\b(except|least likely|not true|incorrect)\b)", RegexOptions.None, Limit);
    private static readonly Regex SentenceEnd = new(@"(?<=[.?!])\s+", RegexOptions.None, Limit);

    private static readonly (string, string)[] Opposites =
    [
        ("increase", "decrease"), ("increased", "decreased"), ("increased", "reduced"), ("increase", "reduce"), ("more", "less"), ("higher", "lower"),
        ("before", "after"), ("start", "stop"), ("continue", "stop"), ("rise", "fall"), ("better", "worse"), ("improved", "worsened"),
    ];

    public static List<AiccRdCheck> Run(JsonObject paper, AiccRdPart part)
    {
        var items = Objects(paper["items"]).OrderBy(i => Int(i, "number")).ToList();
        var checks = new List<AiccRdCheck>();
        var choice = items.Where(i => (i["revised"] as JsonObject)?["options"] is JsonObject).ToList();
        var lettered = choice.Count > 0 ? choice : items.Where(i => Str(i, "type") == AiccRd.Matching).ToList();
        if (lettered.Count == 0) return checks;

        var letters = choice.Count > 0 ? "ABCD"[..Math.Clamp(part.Options, 2, 4)] : "ABCD";
        checks.Add(Result("key_letter_pattern", Letters(lettered, letters, part.Letter == "C"), "No letter run, repeat or unused letter."));
        if (choice.Count == 0) return checks;

        checks.Add(Result("option_tells", Tells(paper, choice), "No option stands out by length, hedging, negation or borrowed wording."));
        var negative = choice.Where(i => NegativeStem.IsMatch(Str(i["revised"], "stem") ?? "")).Select(Number).ToList();
        checks.Add(Result("negative_stems", negative.Count == 0 ? [] : [$"Negative stem in question(s) {string.Join(", ", negative)}."], "No negative stem."));
        if (Position(paper, choice, part.Listening) is { } positions)
            checks.Add(Result("evidence_position", positions, "The evidence sits in varied places."));
        return checks;
    }

    private static AiccRdCheck Result(string key, List<string> alerts, string clean)
        => new(key, alerts.Count == 0 ? AiccRdReport.Pass : AiccRdReport.Hold, alerts.Count == 0 ? clean : string.Join(" ", alerts));

    private static string Number(JsonObject item) => Str(item, "number") ?? "?";

    private static char Key(JsonObject item) => TextLetter(Str(item["revised"], "key")) is { Length: 1 } k ? k[0] : '?';

    /// <summary>Letter patterns over the part, and over each block (Part C has one block per text).</summary>
    private static List<string> Letters(List<JsonObject> items, string letters, bool perText)
    {
        var alerts = new List<string>();
        var keys = items.Select(Key).ToList();
        string Span(int from, int count) => $"{Number(items[from])}-{Number(items[from + count - 1])}";

        var run = Tunables.AiccRdPatternRun.Value;
        for (var i = 0; i + run <= keys.Count; i++)
            if (keys.Skip(i).Take(run).Distinct().Count() == 1) { alerts.Add($"The same letter {run} times in a row (questions {Span(i, run)})."); break; }
        for (var i = 0; i + 4 <= keys.Count; i++)
            if (keys[i] != keys[i + 1] && keys[i] == keys[i + 2] && keys[i + 1] == keys[i + 3]) { alerts.Add($"Two letters alternate (questions {Span(i, 4)})."); break; }
        for (var i = 0; i + 3 <= keys.Count; i++)
        {
            var step = keys[i + 1] - keys[i];
            if (Math.Abs(step) == 1 && keys[i + 2] - keys[i + 1] == step) { alerts.Add($"The letters run in order (questions {Span(i, 3)})."); break; }
        }

        var blocks = perText ? items.GroupBy(i => Str(i, "text_ref") ?? "").Select(g => g.ToList()).ToList() : [items];
        foreach (var block in blocks)
        {
            var counts = block.GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
            var from = $"{Number(block[0])}-{Number(block[^1])}";
            var unused = letters.Where(l => !counts.ContainsKey(l)).ToList();
            if (unused.Count > 0) alerts.Add($"Questions {from} never use {string.Join(", ", unused)}.");
            if (counts.Values.Max() >= Tunables.AiccRdPatternRepeat.Value) alerts.Add($"Questions {from} use one letter {counts.Values.Max()} times.");
        }

        if (blocks.Count > 1)
        {
            var sequences = blocks.Select(b => new string(b.Select(Key).ToArray())).ToList();
            if (sequences.Distinct().Count() < sequences.Count) alerts.Add("Two blocks have the same letter sequence.");
            else if (sequences.Where(s => s.Length >= 3).Select(s => s[..3]).GroupBy(s => s).Any(g => g.Count() > 1)) alerts.Add("Two blocks open with the same three letters.");
            if (blocks.All(b => b.GroupBy(Key).Count() == letters.Length && b.GroupBy(Key).Select(g => g.Count()).Distinct().Count() == 1))
                alerts.Add("Every block uses each letter exactly equally often.");
        }

        return alerts;
    }

    internal static IEnumerable<string> RepeatedSequences(List<JsonObject> block)
    {
        var repeat = Tunables.AiccRdRepeatedKeys.Value;
        var sequence = new string(block.Select(Key).ToArray());
        for (var i = 0; i + 2 * repeat <= sequence.Length; i++)
        {
            var next = sequence.IndexOf(sequence.Substring(i, repeat), i + repeat, StringComparison.Ordinal);
            if (next < 0) continue;
            yield return $"Part {Str(block[i], "part")} questions {Number(block[i])} to {Number(block[i + repeat - 1])} repeat the answer sequence in questions {Number(block[next])} to {Number(block[next + repeat - 1])}.";
        }
    }

    internal static List<string> PaperAlerts(JsonObject b, JsonObject c, IEnumerable<JsonObject> peers)
    {
        static List<JsonObject> Ordered(JsonObject paper) => Objects(paper["items"]).OrderBy(i => Int(i, "number")).ToList();
        static string Sequence(IEnumerable<JsonObject> items) => new(items.Select(Key).ToArray());
        var alerts = new List<string>();
        var first = Ordered(b);
        var second = Ordered(c);
        var opening = Sequence(first.Take(3));
        if (opening.Length == 3 && second.GroupBy(i => Str(i, "text_ref")).Any(g => Sequence(g.Take(3)) == opening))
            alerts.Add("Parts B and C open with the same three answer letters.");
        var items = first.Concat(second).ToList();
        if (AiccRdReport.PartOf(b).Listening)
        {
            var limit = Tunables.AiccRdMechanismLimit.Value;
            foreach (var group in items.GroupBy(i => Normalise(Str((i["gs"] as JsonObject)?["evidence_record"], "mechanism_tag"))))
            {
                var numbers = string.Join(", ", group.Select(Number));
                if (group.Key.Length == 0) alerts.Add($"Check missing listening mechanisms for questions {numbers}.");
                else if (group.Count() > limit) alerts.Add($"Questions {numbers} use the same listening mechanism.");
            }
        }
        var length = Tunables.AiccRdSharedKeys.Value;
        var shared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var peer in peers)
        {
            var sequence = Sequence(Ordered(peer));
            for (var i = 0; i + length <= sequence.Length; i++) shared.Add(sequence.Substring(i, length));
        }
        foreach (var (paper, block) in new[] { (b, first), (c, second) })
        {
            if (block.Count > 0 && Position(paper, block, AiccRdReport.PartOf(paper).Listening) is null)
                alerts.Add($"Part {Str(block[0], "part")} has too few comparable evidence positions. Review them manually.");
            alerts.AddRange(RepeatedSequences(block));
            var sequence = Sequence(block);
            for (var i = 0; i + length <= sequence.Length; i++)
                if (shared.Contains(sequence.Substring(i, length)))
                    alerts.Add($"Part {Str(block[i], "part")} questions {Number(block[i])} to {Number(block[i + length - 1])} share an answer sequence with another paper.");
        }
        return alerts;
    }

    private static List<string> Tells(JsonObject paper, List<JsonObject> items)
    {
        var alerts = new List<string>();
        var texts = Objects(paper["texts"]);
        var longest = new List<string>();
        var shortest = new List<string>();
        var most = new List<string>();
        var least = new List<string>();
        var hedged = new List<string>();
        var negated = new List<string>();
        var copied = new List<string>();
        var pairs = new List<string>();

        foreach (var item in items)
        {
            var options = ((JsonObject)item["revised"]!["options"]!).ToDictionary(o => o.Key, o => Normalise(o.Value?.ToString()));
            var key = Key(item).ToString();
            if (!options.TryGetValue(key, out var right)) continue;
            var wrong = options.Where(o => o.Key != key).Select(o => o.Value).ToList();
            if (wrong.Count == 0) continue;
            var number = Number(item);

            if (wrong.All(w => right.Length > w.Length)) longest.Add(number);
            if (wrong.All(w => right.Length < w.Length)) shortest.Add(number);
            if (Hedge.IsMatch(right) && wrong.Count(w => Hedge.IsMatch(w)) < Math.Min(2, wrong.Count)) hedged.Add(number);
            if (Negation.IsMatch(right) && !wrong.Any(w => Negation.IsMatch(w))) negated.Add(number);

            var text = Normalise(Str(AiccRdText.TextOf(texts, item), "body"));
            var inText = Words(text).ToHashSet();
            int Shared(string option) => Words(option).Where(w => w.Length >= 4).Distinct().Count(inText.Contains);
            if (wrong.All(w => Shared(right) > Shared(w))) most.Add(number);
            if (wrong.All(w => Shared(right) < Shared(w))) least.Add(number);
            var spaced = " " + string.Join(' ', Words(text)) + " ";
            var own = Words(right);
            var run = Tunables.AiccRdPatternCopiedWords.Value;
            if (Enumerable.Range(0, Math.Max(0, own.Count - run + 1)).Any(i => spaced.Contains(" " + string.Join(' ', own.Skip(i).Take(run)) + " ", StringComparison.Ordinal)))
                copied.Add(number);

            var all = options.Values.ToList();
            if (all.SelectMany((a, i) => all.Skip(i + 1).Select(b => (a, b))).Any(p => Mirrored(p.a, p.b))) pairs.Add(number);
        }

        var share = Tunables.AiccRdPatternTellShare.Value;
        void Often(List<string> found, string what)
        {
            if (found.Count > share * items.Count) alerts.Add($"The key is {what} in {found.Count} of {items.Count} questions ({string.Join(", ", found)}).");
        }

        Often(longest, "the longest option");
        Often(shortest, "the shortest option");
        Often(most, "the option sharing most words with the text");
        Often(least, "the option sharing fewest words with the text");
        if (hedged.Count > 0) alerts.Add($"Only the key is carefully hedged, or nearly so: question(s) {string.Join(", ", hedged)}.");
        if (negated.Count > 0) alerts.Add($"The key is the only negative option: question(s) {string.Join(", ", negated)}.");
        if (copied.Count > 0) alerts.Add($"The key copies the text's wording: question(s) {string.Join(", ", copied)}.");
        if (pairs.Count > 0) alerts.Add($"Two options are opposites of each other (read by hand): question(s) {string.Join(", ", pairs)}.");
        return alerts;
    }

    private static List<string> Words(string text) => Word.Matches(text).Select(m => m.Value).ToList();

    /// <summary>Two options that differ only by a "not" or by a pair of opposite words.</summary>
    private static bool Mirrored(string a, string b)
    {
        var left = Words(a).ToHashSet();
        var right = Words(b).ToHashSet();
        var both = left.Count(right.Contains);
        var either = left.Count + right.Count - both;
        if (either == 0 || both < 0.6 * either) return false;
        return Negation.IsMatch(a) != Negation.IsMatch(b)
               || Opposites.Any(o => left.Contains(o.Item1) && right.Contains(o.Item2) || left.Contains(o.Item2) && right.Contains(o.Item1));
    }

    /// <summary>Reading uses the paragraph containing the evidence. Listening uses the speaker's turn.</summary>
    private static List<string>? Position(JsonObject paper, List<JsonObject> items, bool listening)
    {
        var texts = Objects(paper["texts"]);
        var first = 0;
        var last = 0;
        var placed = 0;
        foreach (var item in items)
        {
            var body = Str(AiccRdText.TextOf(texts, item), "body") ?? "";
            var quote = Str(item["evidence"], "quote");
            var unit = body.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(l => QuoteInText(quote, l));
            if (unit is null) continue;
            var sentences = SentenceEnd.Split(unit).Where(s => s.Trim().Length > 0).ToList();
            var at = QuoteStart(quote, unit);
            if (at < 0 || sentences.Count < 3) continue;
            var index = 0;
            for (var seen = 0; index < sentences.Count - 1; index++)
            {
                seen += Normalise(sentences[index]).Length + 1;
                if (seen > at) break;
            }

            placed++;
            if (index == 0) first++;
            if (index == sentences.Count - 1) last++;
        }

        var share = Tunables.AiccRdPatternTellShare.Value;
        var where = listening ? "speaker's turn" : "paragraph";
        var alerts = new List<string>();
        if (placed < 3) return null;
        if (first > share * placed) alerts.Add($"The answer is in the first sentence of its {where} in {first} of {placed} questions.");
        if (last > share * placed) alerts.Add($"The answer is in the last sentence of its {where} in {last} of {placed} questions.");
        return alerts;
    }
}

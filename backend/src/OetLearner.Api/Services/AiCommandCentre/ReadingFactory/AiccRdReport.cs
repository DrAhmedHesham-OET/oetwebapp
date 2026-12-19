using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

public sealed record AiccRdCheck(string Key, string Result, string Detail);

/// <summary>One row of the rule coverage matrix. Stage = the rule's gate; Method = what judged it in this slice.</summary>
public sealed record AiccRdRow(string Id, string Version, string Part, string Stage, string Severity, string Method, string Result, string Note);

public sealed record AiccRdResult(string AssetId, string VersionId, string Verdict, IReadOnlyList<AiccRdCheck> Checks, IReadOnlyList<AiccRdRow> Matrix);

public sealed record AiccRdProblem(string Check, string? ItemId, string Detail);

/// <summary>Pure text and JSON helpers of the Reading Factory: the deterministic word count, evidence quotes, answer comparison and reading model replies.</summary>
public static class AiccRdText
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);
    private static readonly Regex TableRule = new(@"^\s*\|?\s*:?-{2,}.*$", RegexOptions.Multiline, Limit);
    private static readonly Regex Markup = new(@"[|*#_>`]", RegexOptions.None, Limit);
    private static readonly Regex LeadingLetter = new(@"^\s*(?:text\s*)?\(?([a-d])(?![a-z])", RegexOptions.IgnoreCase, Limit);
    private static readonly Regex Banned = new(@"\bAI\b|\bA\.I\.|(?i:\bautomation\b)", RegexOptions.None, Limit);

    /// <summary>The body of a stage prompt file: the part between its first two "---" lines.</summary>
    public static string PromptBody(string file)
    {
        var lines = file.Replace("\r\n", "\n").Split('\n');
        var cuts = Enumerable.Range(0, lines.Length).Where(i => lines[i].Trim() == "---").ToList();
        if (cuts.Count == 0) return file.Trim();
        var to = cuts.Count > 1 ? cuts[1] : lines.Length;
        return string.Join('\n', lines[(cuts[0] + 1)..to]).Trim();
    }

    public static int CountWords(string? title, string? body)
    {
        var text = TableRule.Replace((title ?? "") + "\n" + (body ?? ""), " ");
        return Markup.Replace(text, " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(t => t.Any(char.IsLetterOrDigit));
    }

    /// <summary>The text a question points at: the full id, else its last segment, as the paper check reads it.</summary>
    public static JsonObject? TextOf(IReadOnlyList<JsonObject> texts, JsonObject item)
    {
        var reference = Str(item, "text_ref")?.Trim() ?? "";
        return texts.FirstOrDefault(t => string.Equals(Str(t, "id"), reference, StringComparison.OrdinalIgnoreCase))
               ?? texts.FirstOrDefault(t => string.Equals((Str(t, "id") ?? "").Split('-')[^1], reference.Split('-')[^1], StringComparison.OrdinalIgnoreCase));
    }

    public static string Normalise(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var text = value.Normalize(NormalizationForm.FormKC)
            .Replace('\u2018', '\'').Replace('\u2019', '\'').Replace('\u201c', '"').Replace('\u201d', '"').Replace('\u2013', '-').Replace('\u2014', '-');
        return string.Join(' ', Markup.Replace(text, "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
    }

    /// <summary>True when the quote's fragments (split on an ellipsis) appear in order in the text.</summary>
    public static bool QuoteInText(string? quote, string? text) => QuoteStart(quote, text) >= 0;

    /// <summary>Where the quote begins in the normalised text, or -1 when its fragments are not all there in order.</summary>
    public static int QuoteStart(string? quote, string? text)
    {
        var haystack = Normalise(text);
        var at = 0;
        var start = -1;
        foreach (var part in (quote ?? "").Split(new[] { "...", "\u2026" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var needle = Normalise(part);
            if (needle.Length == 0) continue;
            var found = haystack.IndexOf(needle, at, StringComparison.Ordinal);
            if (found < 0) return -1;
            if (start < 0) start = found;
            at = found + needle.Length;
        }

        return start;
    }

    public static string? TextLetter(string? answer)
    {
        var match = LeadingLetter.Match(answer ?? "");
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    public static bool HasBannedWording(string text) => Banned.IsMatch(text);

    public static string? Str(JsonNode? node, string name) => node is JsonObject o && o[name] is JsonValue v ? v.ToString() : null;

    public static int? Int(JsonNode? node, string name) => int.TryParse(Str(node, name), out var value) ? value : null;

    public static List<JsonObject> Objects(JsonNode? node) => node is JsonArray a ? a.OfType<JsonObject>().ToList() : [];

    public static IEnumerable<string> DistractorReasons(JsonObject item)
    {
        static string? Reason(JsonNode? value) => value is JsonObject o
            ? Str(o, "reason") ?? $"{Str(o, "attraction")} {Str(o, "failure") ?? Str(o, "why_wrong")}"
            : value?.ToString();
        if (item["distractors"] is JsonObject wrong)
            foreach (var other in wrong) yield return $"Why not {other.Key}: {Reason(other.Value)}";
        foreach (var other in Objects(item["distractors"]))
            yield return $"Why not {Str(other, "answer") ?? Str(other, "option") ?? Str(other, "form")}: {Reason(other)}";
    }

    public static JsonObject? ParseObject(string? completion)
    {
        var raw = AiccWrStepSupport.ExtractJson(completion);
        return raw is null ? null : JsonNode.Parse(raw) as JsonObject;
    }

    /// <summary>The list of a reply that is either <c>{"wrapper":[...]}</c> or a bare array.</summary>
    public static JsonArray? ParseArray(string? completion, string wrapper)
    {
        if (ParseObject(completion)?[wrapper] is JsonArray wrapped) return wrapped;
        var start = completion?.IndexOf('[') ?? -1;
        var end = completion?.LastIndexOf(']') ?? -1;
        if (start < 0 || end <= start) return null;
        try
        {
            return JsonNode.Parse(completion![start..(end + 1)]) as JsonArray;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The required fields of an uploaded JSON schema that a value does not have (objects, their properties and array items).</summary>
    public static List<string> MissingRequired(JsonNode? node, string schemaJson)
    {
        using var schema = JsonDocument.Parse(schemaJson);
        var missing = new List<string>();
        Walk(node, schema.RootElement, "", missing);
        return missing;
    }

    private static void Walk(JsonNode? node, JsonElement schema, string path, List<string> missing)
    {
        if (schema.ValueKind != JsonValueKind.Object || missing.Count > 20) return;
        if (node is JsonObject o)
        {
            if (schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array)
                foreach (var name in required.EnumerateArray())
                    if (name.GetString() is { } n && !o.ContainsKey(n)) missing.Add(path + n);
            if (schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
                foreach (var property in properties.EnumerateObject())
                    if (o[property.Name] is { } child) Walk(child, property.Value, path + property.Name + ".", missing);
        }
        else if (node is JsonArray a && schema.TryGetProperty("items", out var items))
        {
            for (var i = 0; i < a.Count; i++) Walk(a[i], items, path + i + ".", missing);
        }
    }
}

/// <summary>The blueprint values the code checks against. They come from the accepted blueprint, never from a constant.</summary>
public static class AiccRdBlueprint
{
    public static (int Low, int High)? Range(JsonNode? partA, string name)
        => partA is JsonObject o && o[name] is JsonArray { Count: 2 } r
           && int.TryParse(r[0]?.ToString(), out var low) && int.TryParse(r[1]?.ToString(), out var high) ? (low, high) : null;

    public static Dictionary<string, int>? Mix(JsonNode? partA)
    {
        if (partA is not JsonObject o || o["item_mix"] is not JsonObject mix) return null;
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in mix)
        {
            if (!int.TryParse(pair.Value?.ToString(), out var n)) return null;
            counts[pair.Key] = n;
        }

        return counts.Count == 0 ? null : counts;
    }

    public static bool Usable(JsonNode? blueprint, AiccRdPart part)
        => blueprint is JsonObject b && b[part.BlueprintKey] is JsonObject a && Range(a, "word_range") is not null && Range(a, "per_text_range") is not null && Mix(a) is not null;
}

/// <summary>Code-only validation of one part's draft and the rule coverage matrix. A rule passes only when the code checks all of it; a rule that needs a
/// person, an independent model or a check this slice does not have is HOLD, never PASS.</summary>
public static class AiccRdReport
{
    public const string Pass = "PASS";
    public const string Fail = "FAIL";
    public const string Hold = "HOLD";
    public const string NotRun = "NOT RUN";

    /// <summary>A draft holds one part; its items name it, and the paper names its skill.</summary>
    public static AiccRdPart PartOf(JsonObject paper)
        => AiccRdPart.Of(AiccRdText.Str(AiccRdText.Objects(paper["items"]).FirstOrDefault(), "part"), AiccRdText.Str(paper, "skill"));

    /// <summary>The paper's title with the part letter its questions have. Some re-checked drafts were saved as "Part A" whatever they were.</summary>
    public static string? Heading(JsonObject paper)
    {
        var part = PartOf(paper);
        return AiccRdText.Str(paper, "title") is { } title
            ? Regex.Replace(title, $"^{part.SkillName} Part [ABC]:", $"{part.SkillName} Part {part.Letter}:")
            : null;
    }

    /// <summary>True when the answer matches the item's key (a letter for matching and multiple choice; otherwise the key or an accepted variant).</summary>
    public static bool Agrees(JsonObject item, string? answer)
    {
        var revised = item["revised"];
        var key = AiccRdText.Str(revised, "key");
        if (string.Equals(AiccRdText.Str(item, "type"), AiccRd.Matching, StringComparison.OrdinalIgnoreCase) || (revised as JsonObject)?["options"] is JsonObject)
            return AiccRdText.TextLetter(answer) is { } letter && letter == AiccRdText.TextLetter(key);

        var given = AiccRdText.Normalise(answer).TrimEnd('.');
        if (given.Length == 0) return false;
        var accepted = revised is JsonObject r && r["accepted"] is JsonArray a ? a.Select(x => x?.ToString()) : Enumerable.Empty<string?>();
        return accepted.Append(key).Any(x => AiccRdText.Normalise(x).TrimEnd('.') == given);
    }

    /// <summary>A written answer printed in its own question is a cue, whatever the blind reader replied ("36 months" for a "3 years" key).</summary>
    public static bool PrintedInStem(JsonObject item)
    {
        if (item["revised"] is not JsonObject revised || revised["options"] is JsonObject
            || string.Equals(AiccRdText.Str(item, "type"), AiccRd.Matching, StringComparison.OrdinalIgnoreCase)) return false;
        var stem = AiccRdText.Normalise(AiccRdText.Str(revised, "heading") + " " + AiccRdText.Str(revised, "stem"));
        var accepted = revised["accepted"] is JsonArray a ? a.Select(x => x?.ToString()) : Enumerable.Empty<string?>();
        return accepted.Append(AiccRdText.Str(revised, "key")).Select(x => AiccRdText.Normalise(x).TrimEnd('.'))
            .Any(x => x.Length > 0 && Regex.IsMatch(stem, $@"(?<!\w){Regex.Escape(x)}(?!\w)", RegexOptions.None, TimeSpan.FromSeconds(1)));
    }

    private static string PatternCheck(string ruleId) => ruleId switch
    {
        "X-02" or "X-03" => "key_letter_pattern",
        "X-09" => "evidence_position",
        _ => "option_tells",
    };

    private static int[] Numbers(Tunable<string> setting, int count)
    {
        var read = Regex.Matches(setting.Value, @"\d+").Select(m => int.TryParse(m.Value, out var n) ? n : 0).ToArray();
        return read.Length == count ? read : Regex.Matches(setting.Definition.Default, @"\d+").Select(m => int.Parse(m.Value)).ToArray();
    }

    private static bool FollowsTemplate(Dictionary<string, int> counts)
    {
        var want = Numbers(Tunables.AiccRdPartATemplate, 3);
        return counts.Count == 3 && counts.GetValueOrDefault(AiccRd.Matching) == want[0]
               && counts.GetValueOrDefault("ShortAnswer") == want[1] && counts.GetValueOrDefault("SentenceCompletion") == want[2];
    }

    /// <summary>Body words (title excluded) of each extract or long text, and the paragraphs of a long text.</summary>
    private static (string, string) ExtractLengths(List<JsonObject> texts, string letter)
    {
        if (letter is not ("B" or "C")) return (NotRun, "Applies to Parts B and C.");
        var limits = Numbers(Tunables.AiccRdTextLimits, 6);
        var (low, high) = letter == "B" ? (limits[0], limits[1]) : (limits[2], limits[3]);
        var outside = new List<string>();
        foreach (var text in texts)
        {
            var lines = (AiccRdText.Str(text, "body") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (lines.Count > 0 && AiccRdText.Normalise(lines[0]) == AiccRdText.Normalise(AiccRdText.Str(text, "title"))) lines.RemoveAt(0);
            var words = AiccRdText.CountWords(null, string.Join('\n', lines));
            var paragraphs = lines.Count(l => l[0] is not ('#' or '|'));
            if (words < low || words > high || letter == "C" && (paragraphs < limits[4] || paragraphs > limits[5]))
                outside.Add($"{AiccRdText.Str(text, "id")}: {words} words, {paragraphs} paragraphs");
        }

        return outside.Count == 0 ? (Pass, $"Body words and paragraphs of Part {letter} are inside the limits.") : (Hold, string.Join("; ", outside) + ".");
    }

    private static (string, string) Statuses(List<JsonObject> texts, List<JsonObject> items)
    {
        var bad = texts.Concat(items).Where(x => AiccRdText.Str(x["gs"], "status")?.ToLowerInvariant() is not ("approved" or "draft" or "rejected" or "superseded"))
            .Select(x => AiccRdText.Str(x, "id") ?? "?").ToList();
        return bad.Count == 0 ? (Pass, "") : (Fail, "No valid status on: " + string.Join(", ", bad) + ".");
    }

    /// <summary>Every evidence quote must be findable in its text. Paragraph and sentence numbers are not verified, so this never passes.</summary>
    private static (string, string) Quotes(List<JsonObject> texts, List<JsonObject> items)
    {
        var byId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in texts)
            if (!byId.TryAdd(AiccRdText.Str(t, "id") ?? "", AiccRdText.Str(t, "title") + "\n" + AiccRdText.Str(t, "body")))
                return (Fail, "Give each text a distinct identifier.");
        var missing = new List<string>();
        var loose = new List<string>();
        foreach (var item in items)
        {
            var key = AiccRdText.Str(item["revised"], "key");
            var reference = AiccRdText.Str(item, "text_ref") ?? "";
            var text = byId.GetValueOrDefault(reference)
                       ?? byId.FirstOrDefault(t => t.Key.EndsWith("-" + (AiccRdText.TextLetter(key) ?? reference), StringComparison.OrdinalIgnoreCase)).Value;
            var quote = AiccRdText.Str(item["evidence"], "quote")?.Trim();
            var number = AiccRdText.Str(item, "number") ?? "?";
            if (string.IsNullOrEmpty(quote) || text is null || !AiccRdText.QuoteInText(quote, text)) missing.Add(number);
            else if (!Regex.IsMatch(text, $@"(?<!\w){Regex.Escape(quote)}(?!\w)", RegexOptions.None, TimeSpan.FromSeconds(1))) loose.Add(number);
        }

        if (missing.Count > 0) return (Fail, "Evidence quote not found for question(s) " + string.Join(", ", missing) + ".");
        return (Hold, (loose.Count == 0 ? "Every quote is word for word." : "Quote is not word for word for question(s) " + string.Join(", ", loose) + ".")
                      + " Paragraph and sentence numbers need a person.");
    }

    /// <summary>The structural problems of a paper that need no source file.</summary>
    public static List<AiccRdProblem> PaperProblems(JsonObject paper)
    {
        var problems = new List<AiccRdProblem>();
        var texts = AiccRdText.Objects(paper["texts"]);
        var items = AiccRdText.Objects(paper["items"]);
        var part = PartOf(paper);

        var byLetter = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var bodies = new HashSet<string>();
        foreach (var t in texts)
        {
            var body = AiccRdText.Normalise(AiccRdText.Str(t, "body"));
            if (body.Length == 0 || !bodies.Add(body))
                problems.Add(new("texts", AiccRdText.Str(t, "id"), "A passage or script is empty or repeated."));
            var source = AiccRdText.Str(t, "body") ?? "";
            if (part.Listening)
            {
                var turns = source.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => AiccRdAudioLayout.Turn.Match(line)).ToList();
                if (turns.Any(turn => !turn.Success || string.IsNullOrWhiteSpace(turn.Groups[2].Value)))
                    problems.Add(new("texts", AiccRdText.Str(t, "id"), "Each line needs a speaker name and spoken words."));
                source = string.Join("\n", turns.Select(turn => turn.Groups[2].Value.Trim()));
            }
            else source = AiccRdText.Str(t, "title") + "\n" + source;
            byLetter[(AiccRdText.Str(t, "id") ?? "").Split('-')[^1]] = source;
        }
        if (texts.Count != part.TextKeys.Count || !part.TextKeys.All(byLetter.ContainsKey))
            problems.Add(new AiccRdProblem("texts", null, $"Part {part.Letter} needs {part.TextKeys.Count} texts, {part.TextLabel(0)} to {part.TextLabel(part.TextKeys.Count - 1)}."));
        var kinds = texts.Select(t => AiccRdText.Str(t["gs"], "document_type")?.Trim().ToLowerInvariant()).ToList();
        if (part == AiccRdPart.A && (kinds.Any(string.IsNullOrEmpty) || kinds.Distinct().Count() != kinds.Count))
            problems.Add(new AiccRdProblem("texts", null, "Each text needs its own document type."));

        var numbers = items.Select(i => AiccRdText.Int(i, "number") ?? 0).OrderBy(n => n).ToList();
        if (!numbers.SequenceEqual(Enumerable.Range(part.FirstNumber, part.Items)))
            problems.Add(new AiccRdProblem("numbering", null, $"Part {part.Letter} needs {part.Items} questions numbered {part.FirstNumber} to {part.FirstNumber + part.Items - 1} without gaps or repeats."));

        // A recording is heard once, so the questions on one script must follow the order in which their answers are said.
        var heard = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var questions = new HashSet<string>();
        foreach (var item in items.OrderBy(i => AiccRdText.Int(i, "number")))
        {
            var id = AiccRdText.Str(item, "id");
            var number = AiccRdText.Str(item, "number");
            var matching = string.Equals(AiccRdText.Str(item, "type"), AiccRd.Matching, StringComparison.OrdinalIgnoreCase);
            var key = AiccRdText.Str(item["revised"], "key")?.Trim();
            var reference = AiccRdText.Str(item, "text_ref")?.Trim().Split('-')[^1];
            reference = AiccRdText.TextLetter(reference) ?? reference;
            var type = AiccRdText.Str(item, "type");
            var validType = part.ChoiceType is not null ? type == part.ChoiceType
                : part.Listening ? type == AiccRd.Gap : matching || type is "ShortAnswer" or "SentenceCompletion";
            if (!validType || AiccRdText.Str(item, "part") != part.Letter)
                problems.Add(new("numbering", id, $"Question {number} has the wrong part or question type."));
            if (matching && (key is not ("A" or "B" or "C" or "D") || key != reference))
                problems.Add(new("keys", id, $"Question {number} must name the same text in its key and evidence."));
            if (part != AiccRdPart.A && AiccRdText.Int(item, "number") is int n && n >= part.FirstNumber && n < part.FirstNumber + part.Items)
            {
                var block = (n - part.FirstNumber) / (part.Items / part.TextKeys.Count);
                if (reference != part.TextKeys[block])
                    problems.Add(new("evidence", id, $"Question {number} must use {part.TextLabel(block)}."));
            }

            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id.Trim()))
                problems.Add(new("numbering", id, $"Question {number} needs a distinct identifier."));
            var stem = AiccRdText.Normalise(AiccRdText.Str(item["revised"], "stem"));
            if (stem.Length == 0)
                problems.Add(new("keys", id, $"Question {number} has no stem."));
            if (part.ChoiceType is not null && (item["revised"] as JsonObject)?["options"] is JsonObject choices)
            {
                var values = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var label in "ABCD".Take(part.Options))
                {
                    var value = choices[label.ToString()] is JsonValue v && v.TryGetValue<string>(out var raw)
                        ? AiccRdText.Normalise(raw) : "";
                    if (value.Length == 0 || !values.Add(value))
                        problems.Add(new("keys", id, $"Question {number} needs distinct, nonempty text for option {label}."));
                }
                if (!questions.Add(JsonSerializer.Serialize(new { stem, values })))
                    problems.Add(new("keys", id, $"Question {number} repeats another question and its choices."));
            }

            if (string.IsNullOrEmpty(key) || AiccRdText.Normalise(key).Length == 0)
                problems.Add(new AiccRdProblem("keys", id, $"Question {number} has no key."));
            else if (matching && (AiccRdText.TextLetter(key) is not { } letter || !byLetter.ContainsKey(letter)))
                problems.Add(new AiccRdProblem("keys", id, $"Question {number}: the key is not one of the text letters."));
            else if (part.ChoiceType is not null && ((item["revised"] as JsonObject)?["options"] as JsonObject)?.Count != part.Options)
                problems.Add(new AiccRdProblem("keys", id, $"Question {number} needs {part.Options} options."));
            else if (item["revised"] is JsonObject r && r["options"] is JsonObject options && !options.ContainsKey(key))
                problems.Add(new AiccRdProblem("keys", id, $"Question {number}: the key is not among the options."));

            if (string.IsNullOrEmpty(reference) || !byLetter.TryGetValue(reference, out var text))
            {
                problems.Add(new AiccRdProblem("evidence", id, $"Question {number} does not name the text its evidence is in."));
                continue;
            }

            var position = AiccRdText.QuoteStart(AiccRdText.Str(item["evidence"], "quote"), text);
            if (position < 0)
                problems.Add(new AiccRdProblem("evidence", id, $"Question {number}: the evidence quote is not in text {reference.ToUpperInvariant()}."));
            else if (part.Listening)
            {
                if (heard.TryGetValue(reference, out var before) && (position < before || (part.Letter == "C" && position == before)))
                    problems.Add(new AiccRdProblem("cue_order", id, $"Check the order and location of the audio evidence for question {number}."));
                heard[reference] = position;
            }
            if (!matching && part.ChoiceType is null && !string.IsNullOrEmpty(key) &&
                !Regex.IsMatch(AiccRdText.Normalise(text), $@"(?<!\w){Regex.Escape(AiccRdText.Normalise(key))}(?!\w)", RegexOptions.None, TimeSpan.FromSeconds(1)))
                problems.Add(new AiccRdProblem("evidence", id, $"Question {number}: the answer is not word for word in text {reference.ToUpperInvariant()}."));
        }

        var candidateText = string.Join('\n', texts.SelectMany(t => new[] { AiccRdText.Str(t, "title"), AiccRdText.Str(t, "body") })
            .Concat(items.SelectMany(i => new[] { AiccRdText.Str(i["revised"], "heading"), AiccRdText.Str(i["revised"], "stem"), (i["revised"] as JsonObject)?["options"]?.ToJsonString() })));
        if (AiccRdText.HasBannedWording(candidateText))
            problems.Add(new AiccRdProblem("candidate_wording", null, "The candidate text uses a word candidate files must never contain."));
        return problems;
    }

    private static bool HasResponse(JsonNode? response, bool matching, JsonObject? options)
    {
        var answer = AiccRdText.Str(response, "answer")?.Trim();
        if (string.IsNullOrEmpty(answer) || answer.Equals("null", StringComparison.OrdinalIgnoreCase)) return false;
        if (!matching && options is null) return true;
        var letter = AiccRdText.TextLetter(answer);
        return letter != null && (matching ? letter is "A" or "B" or "C" or "D" : options!.ContainsKey(letter));
    }

    internal static string SolveSummary(JsonObject item)
    {
        if ((item["gs"] as JsonObject)?["solves"] is not JsonArray { Count: > 0 } solves)
            return "No valid response";
        return string.Join(" | ", solves.Select((solve, index) =>
        {
            var second = AiccRdText.Str(solve, "second_defensible")?.Trim();
            var other = string.IsNullOrEmpty(second) || second.Equals("null", StringComparison.OrdinalIgnoreCase)
                ? "" : $" (second defensible answer: {second})";
            return (solves.Count > 1 ? $"#{index + 1} " : "") + ReviewAnswer(item, solve) + other;
        }));
    }

    internal static string ReviewAnswer(JsonObject item, JsonNode? response, bool blind = false)
    {
        var matching = string.Equals(AiccRdText.Str(item, "type"), AiccRd.Matching, StringComparison.OrdinalIgnoreCase);
        var options = (item["revised"] as JsonObject)?["options"] as JsonObject;
        var flag = AiccRdText.Str(response, blind ? "guessed" : "agrees");
        if (!HasResponse(response, matching, options) || flag is not ("true" or "false"))
            return "No valid response";
        var agrees = flag == "true";
        var label = blind ? (agrees ? "matches the key" : "does not match") : (agrees ? "agrees" : "does not agree");
        return $"{AiccRdText.Str(response, "answer")} ({label})";
    }

    internal static (AiccRdCheck Solver, AiccRdCheck Blind) ReviewChecks(IReadOnlyList<JsonObject> items)
    {
        var missing = new List<string>();
        var disputed = new List<string>();
        var unreviewed = new List<string>();
        var clues = new List<string>();
        var reviewed = 0;
        var matches = 0;
        foreach (var item in items)
        {
            var n = AiccRdText.Str(item, "number") ?? "?";
            var gs = item["gs"] as JsonObject;
            var matching = string.Equals(AiccRdText.Str(item, "type"), AiccRd.Matching, StringComparison.OrdinalIgnoreCase);
            var options = (item["revised"] as JsonObject)?["options"] as JsonObject;
            if (gs?["solves"] is not JsonArray { Count: > 0 } solves)
                missing.Add(n);
            else
            {
                if (solves.Any(s => !HasResponse(s, matching, options) ||
                    AiccRdText.Str(s, "agrees") is not ("true" or "false"))) missing.Add(n);
                if (solves.Any(s => HasResponse(s, matching, options) && AiccRdText.Str(s, "agrees") == "false")) disputed.Add(n);
            }

            if (matching) continue;
            var leak = gs?["leakage"];
            var guess = HasResponse(leak, false, options) ? AiccRdText.Str(leak, "guessed") : null;
            if (guess is "true" or "false") reviewed++;
            else unreviewed.Add(n);
            if (guess == "true") matches++;
            if (PrintedInStem(item) || (guess == "true" && (options is null ||
                !string.Equals(AiccRdText.Str(leak, "confidence"), "low", StringComparison.OrdinalIgnoreCase))))
                clues.Add(n);
        }

        var solver = new List<string>();
        if (missing.Count > 0) solver.Add($"Missing or invalid source-based answers for questions {string.Join(", ", missing)}.");
        if (disputed.Count > 0) solver.Add($"The solver disagreed or identified another defensible answer for questions {string.Join(", ", disputed)}.");
        var blind = new List<string>();
        if (unreviewed.Count > 0) blind.Add($"Missing or invalid blind responses for questions {string.Join(", ", unreviewed)}.");
        if (reviewed > 0) blind.Add($"{matches} of {reviewed} questions-only responses matched the key.");
        if (clues.Count > 0) blind.Add($"Check possible answer clues in questions {string.Join(", ", clues)}.");
        return (new AiccRdCheck("solver_agreement", solver.Count == 0 ? Pass : Hold,
                    solver.Count == 0 ? "The no-key solver agreed on every item." : string.Join(" ", solver)),
                new AiccRdCheck("leakage_diagnostic", unreviewed.Count == 0 && clues.Count == 0 ? Pass : Hold,
                    blind.Count == 0 ? "No eligible questions." : string.Join(" ", blind)));
    }

    public static (string Verdict, List<AiccRdCheck> Checks, List<AiccRdRow> Matrix) Evaluate(
        JsonObject paper, JsonNode? blueprint, string rulesJson, string paperSchemaJson)
    {
        var texts = AiccRdText.Objects(paper["texts"]);
        var items = AiccRdText.Objects(paper["items"]);
        var part = PartOf(paper);
        var planned = blueprint is JsonObject b ? b[part.BlueprintKey] : null;
        var problems = PaperProblems(paper);
        var words = texts.Select(t => AiccRdText.CountWords(AiccRdText.Str(t, "title"), AiccRdText.Str(t, "body"))).ToList();
        var total = words.Sum();
        var range = AiccRdBlueprint.Range(planned, "word_range");
        var perText = AiccRdBlueprint.Range(planned, "per_text_range");
        var mix = AiccRdBlueprint.Mix(planned);
        var totalOk = range is { } r && total >= r.Low && total <= r.High;
        var perTextOk = perText is { } p && words.All(w => w >= p.Low && w <= p.High);
        var counts = items.GroupBy(i => AiccRdText.Str(i, "type") ?? "").ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var mixOk = mix is not null && items.Count == mix.Values.Sum() && mix.All(m => counts.GetValueOrDefault(m.Key) == m.Value);
        var review = ReviewChecks(items);

        var checks = new List<AiccRdCheck>();
        var unexplained = items.Where(i => !Explained(i, part)).Select(i => AiccRdText.Str(i, "number") ?? "?").ToList();
        checks.Add(new("answer_explanations", unexplained.Count == 0 ? Pass : Hold, unexplained.Count == 0
            ? "Rationales and wrong answer explanations are present."
            : "Check the rationale and wrong answer explanations for question(s) " + string.Join(", ", unexplained) + "."));
        var missing = AiccRdText.MissingRequired(paper, paperSchemaJson);
        checks.Add(new("schema_required_fields", missing.Count == 0 ? Pass : Fail, missing.Count == 0 ? "All required fields are present." : "Missing: " + string.Join(", ", missing)));
        checks.Add(new("item_counts", mix is null ? Hold : mixOk ? Pass : Fail,
            string.Join(", ", counts.Select(c => c.Key + " " + c.Value)) + (mix is null ? "; the blueprint states no mix." : "; blueprint: " + string.Join(", ", mix.Select(m => m.Key + " " + m.Value)))));
        string[] structural = part.Listening
            ? ["texts", "numbering", "keys", "evidence", "cue_order", "candidate_wording"]
            : ["texts", "numbering", "keys", "evidence", "candidate_wording"];
        foreach (var key in structural)
        {
            var found = problems.Where(x => x.Check == key).Select(x => x.Detail).ToList();
            checks.Add(new(key, found.Count == 0 ? Pass : Fail, string.Join(" ", found)));
        }

        checks.Add(new("word_count_total", range is null ? Hold : totalOk ? Pass : Fail, $"{total} words" + (range is { } whole ? $"; blueprint range {whole.Low} to {whole.High}." : ".")));
        checks.Add(new("word_count_per_text", perTextOk ? Pass : Hold, string.Join(", ", words) + (perText is { } each ? $"; blueprint range {each.Low} to {each.High}." : ".")));
        checks.Add(review.Solver);
        checks.Add(review.Blind);
        checks.AddRange(AiccRdPatterns.Run(paper, part));

        var repeats = part.ChoiceType is null ? "" : string.Join(" ", AiccRdPatterns.RepeatedSequences(
            items.OrderBy(i => AiccRdText.Int(i, "number")).ToList()));
        var structureFailed = problems.Any(x => x.Check == "texts");
        var markingFailed = problems.Any(x => x.Check is "keys" or "evidence");
        var matrix = new List<AiccRdRow>();
        using var rules = JsonDocument.Parse(rulesJson);
        var version = AiccWrJson.Str(rules.RootElement, "version") ?? "";
        if (!rules.RootElement.TryGetProperty("rules", out var list) || list.ValueKind != JsonValueKind.Array)
            throw ApiException.Conflict("aicc_rd_rules_unreadable", "rules.json has no list of rules.");
        foreach (var rule in list.EnumerateArray())
        {
            var id = AiccWrJson.Str(rule, "rule_id") ?? "";
            var scope = AiccWrJson.Str(rule, "scope") ?? "";
            var status = AiccWrJson.Str(rule, "status") ?? "";
            var enforcement = AiccWrJson.Str(rule, "enforcement") ?? "";
            string method = "code", result, note;
            if (status != "in force") (method, result, note) = ("none", NotRun, "Rule status: " + status + ".");
            else if (scope is "workflow" or "release" || scope.StartsWith("part ", StringComparison.Ordinal) && scope != "part " + part.Letter)
                (method, result, note) = ("none", NotRun, $"Outside this {part.SkillName} Part {part.Letter} draft.");
            else
                switch (id)
                {
                    case "AR-01" or "ARC-01" or "ASM-01" or "LB-01" or "LA-01":
                        (result, note) = problems.Any(p => p.Check is "texts" or "numbering" or "evidence" or "keys")
                            ? (Fail, "Check the part structure, question types and source assignments.")
                            : (Hold, "Part structure checked. Review the complete paper and its source material.");
                        break;
                    case "ASM-02" or "ASM-06" or "LC-01" when part.Listening:
                        (result, note) = problems.Any(p => p.Check is "evidence" or "cue_order")
                            ? (Fail, "Check the script quotes and their order.")
                            : (Hold, "Script quotes and their order checked. Verify the recording and cues.");
                        break;
                    case "PTA-01":
                        (result, note) = totalOk ? (Hold, "The source count is inside the range; the recount from the candidate PDF is not automated.") : (Fail, "The source word count is outside the range.");
                        break;
                    case "PTA-02":
                        (result, note) = (Hold, perTextOk ? "Inside the range; whether a text was padded needs a person." : "A text is outside the per-text range.");
                        break;
                    case "PTA-05":
                        (result, note) = FollowsTemplate(counts) ? (Pass, "") : (Hold, "The item types differ from the current template.");
                        break;
                    case "ARC-07" when !part.Listening:
                        (result, note) = ExtractLengths(texts, part.Letter);
                        break;
                    case "DAT-05" when !part.Listening:
                        (result, note) = Statuses(texts, items);
                        break;
                    case "DAT-08" when !part.Listening:
                        (result, note) = Quotes(texts, items);
                        break;
                    case "X-09" when part.ChoiceType is not null && !checks.Any(c => c.Key == "evidence_position"):
                        (method, result, note) = ("editor", Hold, "Too few evidence positions for comparison. Review the source manually.");
                        break;
                    // Code checks only part of these rules, so the row stays HOLD and carries what the code found.
                    case "X-02" or "X-03" or "X-09" or "X-13" or "DIF-08" or "RC-10" or "AC-02"
                        when checks.FirstOrDefault(c => c.Key == PatternCheck(id)) is { } seen:
                        (method, result, note) = ("code (part of the rule)", Hold,
                            (seen.Result == Pass ? "" : seen.Detail + " ") +
                            (id is "X-02" or "X-03" && repeats.Length > 0 ? repeats + " " : "") + "The rest of this rule needs a person.");
                        break;
                    case "PTA-06":
                        (result, note) = markingFailed
                            ? (Fail, "A key or an evidence quote failed the code check.")
                            : (Hold, "Keys and quotes checked; the rest of this rule needs a person.");
                        break;
                    case "RA-01":
                        (result, note) = structureFailed ? (Fail, "The four texts or their document types are wrong.") : (Hold, "Text count and document types checked; the rest of this rule needs a person.");
                        break;
                    case "STP-01":
                    case "MK-01":
                        (method, result, note) = ("code and independent solver", review.Solver.Result, review.Solver.Detail);
                        break;
                    default:
                        (method, result, note) = enforcement == "code"
                            ? ("none", Hold, "No automated check in this slice.")
                            : (enforcement, Hold, "Needs " + enforcement + ".");
                        break;
                }

            matrix.Add(new AiccRdRow(id, version, scope, AiccWrJson.Str(rule, "gate") ?? "", AiccWrJson.Str(rule, "severity") ?? "", method, result, note));
        }

        var all = checks.Select(c => c.Result).Concat(matrix.Select(m => m.Result)).ToList();
        return (all.Contains(Fail) ? Fail : all.Contains(Hold) ? Hold : Pass, checks, matrix);
    }

    internal static bool Explained(JsonObject item, AiccRdPart part)
    {
        static bool Has(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s);
        if (!Has(item, "rationale")) return false;
        if (part.ChoiceType is null)
            return item["distractors"] is JsonArray { Count: > 0 } alternatives && alternatives.All(a => a is JsonObject d &&
                (Has(d, "answer") || Has(d, "option") || Has(d, "form")) && (Has(d, "reason") || (Has(d, "attraction") && Has(d, "failure"))));

        var key = AiccRdText.Str(item["revised"], "key");
        return item["distractors"] is JsonObject reasons && reasons.Count == part.Options - 1 &&
            "ABCD".Take(part.Options).Select(c => c.ToString()).Where(l => l != key).All(l =>
                reasons[l] is JsonObject d && Has(d, "attraction") && (Has(d, "failure") || Has(d, "why_wrong")));
    }
}

/// <summary>Turns the standard "Run automatic checks" into a real gate for a Part A draft: a broken key, quote or structure blocks it.</summary>
public sealed class AiccRdValidator : IAiccAssetValidator
{
    public string Name => "reading_part_a_marking";

    public bool Handles(string skill, string assetType)
        => assetType.StartsWith(AiccRd.AssetTypePrefix, StringComparison.Ordinal) || assetType.StartsWith(AiccRd.ListeningAssetTypePrefix, StringComparison.Ordinal);

    public IReadOnlyList<AiccValidationIssue> Validate(AiccAsset asset, string contentJson)
    {
        JsonObject? paper = null;
        try
        {
            paper = JsonNode.Parse(contentJson) as JsonObject;
        }
        catch (JsonException)
        {
        }

        if (paper is null) return [new AiccValidationIssue(AiccSeverities.Critical, "other", "$", "", "The content is not a factory paper.")];
        var issues = AiccRdReport.PaperProblems(paper)
            .Select(p => new AiccValidationIssue(AiccSeverities.High, p.Check == "keys" ? AiccFindingCategories.WrongAnswerKey : "other", p.ItemId ?? p.Check, "", p.Detail))
            .ToList();
        // Answer-pattern holds are notes for the editor of a hand-edited draft: low severity, so they never block.
        issues.AddRange(AiccRdPatterns.Run(paper, AiccRdReport.PartOf(paper)).Where(c => c.Result != AiccRdReport.Pass)
            .Select(c => new AiccValidationIssue(AiccSeverities.Low, "other", c.Key, "", c.Detail)));
        return issues;
    }
}

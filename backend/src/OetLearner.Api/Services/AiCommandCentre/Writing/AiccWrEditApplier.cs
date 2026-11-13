using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrNewSentence(string ParagraphRole, string Text, IReadOnlyList<int> SourceRefs);

public sealed record AiccWrEditPlan(
    string InterpretationEnglish, string Operation, IReadOnlyList<string> TargetSentenceIds, IReadOnlyDictionary<string, string> NewTexts,
    string? AfterId, IReadOnlyList<AiccWrNewSentence> NewSentences);

public sealed record AiccWrDiffLine(string Id, string Change, string? Before, string? After);

public sealed record AiccWrApplyOutcome(
    string NewContentJson, IReadOnlyList<AiccWrDiffLine> Diff, int UntouchedSentences, bool UntouchedIdentical, bool OtherContentIdentical);

/// <summary>The deterministic half of a scoped edit (F03, AT-W4). The model only proposes a plan; this code checks that the plan touches nothing but
/// the sentences it names, applies it to the stored content, and asserts that every other sentence, and every other part of the content, is
/// byte-identical afterwards. A plan that fails a check is never applied. Pure: no I/O, no model call.</summary>
public static class AiccWrEditApplier
{
    public const string OpReplace = "replace";
    public const string OpDelete = "delete";
    public const string OpInsertAfter = "insert_after";
    public static int MaxTargets => Tunables.AiccWrEditMaxTargets.Value;
    public static int MaxNewSentences => Tunables.AiccWrEditMaxNewSentences.Value;
    public static int MaxSentenceChars => Tunables.AiccWrMaxSentenceChars.Value;

    private static readonly JsonSerializerOptions Write = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly Regex SentenceId = new(@"^S(?<n>\d+)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static string NormaliseText(string text) => Regex.Replace(text.Trim(), @"\s+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Reads the model's reply into a plan. Never throws on a malformed reply; the checks below report what is wrong.</summary>
    public static AiccWrEditPlan ReadPlan(JsonElement root)
    {
        var targets = AiccWrJson.Strings(root, "targetSentenceIds");
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("newTexts", out var nt) && nt.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in nt.EnumerateObject())
                if (prop.Value.ValueKind == JsonValueKind.String) texts[prop.Name] = prop.Value.GetString() ?? "";
        }

        var created = AiccWrJson.Items(root, "newSentences")
            .Select(e => new AiccWrNewSentence(
                (AiccWrJson.Str(e, "paragraphRole") ?? AiccWrConstants.RoleOther).Trim().ToLowerInvariant(), AiccWrJson.Str(e, "text") ?? "", AiccWrJson.Ints(e, "sourceRefs")))
            .ToList();
        return new AiccWrEditPlan(
            (AiccWrJson.Str(root, "interpretationEnglish") ?? "").Trim(), (AiccWrJson.Str(root, "operation") ?? "").Trim().ToLowerInvariant(),
            targets, texts, string.IsNullOrWhiteSpace(AiccWrJson.Str(root, "afterId")) ? null : AiccWrJson.Str(root, "afterId")!.Trim(), created);
    }

    /// <summary>Problems that make a plan unusable: unknown ids, an operation that touches more than it names, empty or oversized text.</summary>
    public static IReadOnlyList<string> Validate(AiccWrContent content, AiccWrEditPlan plan)
    {
        var problems = new List<string>();
        var letter = content.ModelAnswer;
        if (letter is null || letter.Sentences.Count == 0) return ["This version has no model answer sentences to edit."];
        var ids = letter.Sentences.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(plan.InterpretationEnglish)) problems.Add("The reply does not restate the instruction in English.");

        if (plan.Operation is not (OpReplace or OpDelete or OpInsertAfter))
        {
            problems.Add("The operation must be replace, delete or insert_after.");
            return problems;
        }

        foreach (var id in plan.TargetSentenceIds)
            if (!ids.Contains(id)) problems.Add($"The sentence id '{id}' does not exist.");
        if (plan.TargetSentenceIds.Distinct(StringComparer.Ordinal).Count() != plan.TargetSentenceIds.Count) problems.Add("A sentence id is listed twice.");
        if (plan.TargetSentenceIds.Count > MaxTargets) problems.Add($"At most {MaxTargets} sentences may be targeted by one edit.");

        switch (plan.Operation)
        {
            case OpReplace:
                if (plan.TargetSentenceIds.Count == 0) problems.Add("A replace edit must name the sentence(s) it changes.");
                if (plan.NewSentences.Count > 0) problems.Add("A replace edit must not add new sentences.");
                foreach (var id in plan.TargetSentenceIds)
                {
                    if (!plan.NewTexts.TryGetValue(id, out var text) || string.IsNullOrWhiteSpace(text)) problems.Add($"There is no new wording for {id}.");
                    else if (NormaliseText(text).Length > MaxSentenceChars) problems.Add($"The new wording for {id} is longer than {MaxSentenceChars} characters.");
                }

                foreach (var key in plan.NewTexts.Keys.Where(k => !plan.TargetSentenceIds.Contains(k, StringComparer.Ordinal)))
                    problems.Add($"New wording is given for '{key}', which the edit does not target: only targeted sentences may change.");
                break;
            case OpDelete:
                if (plan.TargetSentenceIds.Count == 0) problems.Add("A delete edit must name the sentence(s) it removes.");
                if (plan.TargetSentenceIds.Count >= letter.Sentences.Count) problems.Add("A delete edit may not remove every sentence.");
                if (plan.NewTexts.Count > 0 || plan.NewSentences.Count > 0) problems.Add("A delete edit must not carry new wording.");
                break;
            default:
                if (string.IsNullOrWhiteSpace(plan.AfterId) || !ids.Contains(plan.AfterId)) problems.Add("An insert edit must name an existing sentence id in afterId.");
                if (plan.TargetSentenceIds.Count > 0 || plan.NewTexts.Count > 0) problems.Add("An insert edit must not target or replace existing sentences.");
                if (plan.NewSentences.Count < 1 || plan.NewSentences.Count > MaxNewSentences) problems.Add($"An insert edit adds 1 to {MaxNewSentences} sentences.");
                var noteNumbers = content.Notes.Select(n => n.N).ToHashSet();
                foreach (var s in plan.NewSentences)
                {
                    if (string.IsNullOrWhiteSpace(s.Text) || NormaliseText(s.Text).Length > MaxSentenceChars) problems.Add($"A new sentence must have 1 to {MaxSentenceChars} characters of text.");
                    if (!AiccWrConstants.ParagraphRoles.Contains(s.ParagraphRole)) problems.Add($"The paragraph role '{s.ParagraphRole}' is not one the studio knows.");
                    if (s.SourceRefs.Any(r => !noteNumbers.Contains(r))) problems.Add("A new sentence cites a case-note line that does not exist.");
                }

                break;
        }

        return problems;
    }

    private static int IndexOf(JsonArray sentences, string id)
    {
        for (var i = 0; i < sentences.Count; i++)
            if (sentences[i] is JsonObject o && string.Equals(o["id"]?.ToString(), id, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>Applies a validated plan to the stored content and proves the scope: the sentences it did not target are byte-identical, and so is
    /// everything else in the content.</summary>
    public static AiccWrApplyOutcome Apply(string contentJson, AiccWrEditPlan plan)
    {
        if (JsonNode.Parse(contentJson) is not JsonObject root || JsonNode.Parse(contentJson) is not JsonObject before)
            throw ApiException.Conflict("aicc_edit_content_unreadable", "The version content could not be read for editing.");
        if (root["modelAnswer"] is not JsonObject answer || answer["sentences"] is not JsonArray sentences || before["modelAnswer"]?["sentences"] is not JsonArray oldSentences)
            throw ApiException.Conflict("aicc_edit_no_sentences", "The version has no model answer sentences.");

        var oldById = new Dictionary<string, string>(StringComparer.Ordinal);
        var oldOrder = new List<string>();
        foreach (var node in oldSentences)
        {
            var id = node?["id"]?.ToString() ?? "";
            oldById[id] = node?.ToJsonString(Write) ?? "";
            oldOrder.Add(id);
        }

        var diff = new List<AiccWrDiffLine>();
        var touched = new HashSet<string>(StringComparer.Ordinal);
        var created = new HashSet<string>(StringComparer.Ordinal);

        switch (plan.Operation)
        {
            case OpReplace:
                foreach (var id in plan.TargetSentenceIds)
                {
                    var index = IndexOf(sentences, id);
                    if (index < 0 || sentences[index] is not JsonObject node) throw ApiException.Conflict("aicc_edit_unknown_id", $"The sentence '{id}' no longer exists.");
                    var oldText = node["text"]?.ToString() ?? "";
                    var newText = NormaliseText(plan.NewTexts[id]);
                    node["text"] = newText;
                    diff.Add(new AiccWrDiffLine(id, "replaced", oldText, newText));
                    touched.Add(id);
                }

                break;
            case OpDelete:
                foreach (var id in plan.TargetSentenceIds.OrderByDescending(i => IndexOf(sentences, i)))
                {
                    var index = IndexOf(sentences, id);
                    if (index < 0) throw ApiException.Conflict("aicc_edit_unknown_id", $"The sentence '{id}' no longer exists.");
                    var oldText = sentences[index]?["text"]?.ToString() ?? "";
                    sentences.RemoveAt(index);
                    diff.Add(new AiccWrDiffLine(id, "deleted", oldText, null));
                    touched.Add(id);
                }

                diff.Reverse();
                break;
            default:
                {
                    var anchor = IndexOf(sentences, plan.AfterId ?? "");
                    if (anchor < 0) throw ApiException.Conflict("aicc_edit_unknown_id", $"The sentence '{plan.AfterId}' no longer exists.");
                    var next = sentences.Select(s => SentenceId.Match(s?["id"]?.ToString() ?? "")).Where(m => m.Success).Select(m => int.Parse(m.Groups["n"].Value)).DefaultIfEmpty(0).Max() + 1;
                    var paragraph = sentences[anchor]?["paragraph"]?.DeepClone();
                    var position = anchor + 1;
                    foreach (var s in plan.NewSentences)
                    {
                        var id = "S" + next++;
                        var obj = new JsonObject { ["id"] = id, ["paragraphRole"] = s.ParagraphRole };
                        if (paragraph is not null) obj["paragraph"] = paragraph.DeepClone();
                        obj["text"] = NormaliseText(s.Text);
                        var refs = new JsonArray();
                        foreach (var r in s.SourceRefs.Distinct()) refs.Add(r);
                        obj["sourceRefs"] = refs;
                        sentences.Insert(position++, obj);
                        diff.Add(new AiccWrDiffLine(id, "inserted", null, obj["text"]!.ToString()));
                        created.Add(id);
                    }

                    break;
                }
        }

        // The scope proof: untouched sentences are identical and in the same order; nothing else in the content changed.
        var expectedOrder = oldOrder.Where(id => !plan.TargetSentenceIds.Contains(id, StringComparer.Ordinal) || plan.Operation == OpReplace).ToList();
        var identical = true;
        var untouched = 0;
        var newOrder = new List<string>();
        foreach (var node in sentences)
        {
            var id = node?["id"]?.ToString() ?? "";
            if (created.Contains(id)) continue;
            newOrder.Add(id);
            if (touched.Contains(id)) continue;
            untouched++;
            if (!oldById.TryGetValue(id, out var oldJson) || oldJson != node?.ToJsonString(Write)) identical = false;
        }

        if (!newOrder.SequenceEqual(expectedOrder, StringComparer.Ordinal)) identical = false;

        var otherIdentical = true;
        foreach (var (key, value) in before)
        {
            if (key == "modelAnswer") continue;
            if (value?.ToJsonString(Write) != root[key]?.ToJsonString(Write)) otherIdentical = false;
        }

        foreach (var (key, value) in before["modelAnswer"]!.AsObject())
        {
            if (key == "sentences") continue;
            if (value?.ToJsonString(Write) != answer[key]?.ToJsonString(Write)) otherIdentical = false;
        }

        return new AiccWrApplyOutcome(root.ToJsonString(Write), diff, untouched, identical, otherIdentical);
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Content packs (closure specification sections 3, 11 and 12).
//
// The pilot bank under Data/Placement/seed is approved and checksum-verified; it is never edited to
// grow it. New content ships as a PACK: one JSON file listed in packs/index.json together with its
// SHA-256, the author's review record and what it is for. A pack is validated as a whole; one problem
// (a missing key, a duplicate id, an edited file, a malformed stimulus) skips the WHOLE pack and says
// why on the admin page, and the pilot bank keeps serving exactly as before. A pack can never make the
// engine "not ready".
//
// Packs may hold Language Systems / Reading / Listening items with their answer keys and stimuli, and
// alternate complete sets ("forms") of Writing tasks. An attempt is served only the packs that were
// switched on when it started (see PlacementSessionState.ActivePackIds), so content never changes in
// the middle of an attempt and a finished result is never re-derived from different content.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>The author's record of the review a pack needs before it is trusted beyond the closed beta.
/// The words are free ("author_checked", "pending", "passed", "not_applicable"); the admin page shows them.</summary>
public sealed class PlacementPackReview
{
    [JsonPropertyName("key_rationale")] public string KeyRationale { get; set; } = "pending";
    [JsonPropertyName("bias_cultural")] public string BiasCultural { get; set; } = "pending";
    [JsonPropertyName("audio_qc")] public string AudioQc { get; set; } = "not_applicable";
    [JsonPropertyName("expert_signoff")] public string ExpertSignoff { get; set; } = "pending";
    [JsonPropertyName("notes")] public string? Notes { get; set; }
}

public sealed class PlacementPackIndexEntry
{
    [JsonPropertyName("pack_id")] public string PackId { get; set; } = string.Empty;
    /// <summary>Plain file name inside the packs folder.</summary>
    [JsonPropertyName("file")] public string FileName { get; set; } = string.Empty;
    /// <summary>SHA-256 of the pack file with carriage returns removed (the same rule as the seed manifest).</summary>
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = string.Empty;
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("purpose")] public string? Purpose { get; set; }
    [JsonPropertyName("authored")] public string? Authored { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("review")] public PlacementPackReview Review { get; set; } = new();
}

public sealed class PlacementPackIndex
{
    [JsonPropertyName("packs")] public List<PlacementPackIndexEntry> Packs { get; set; } = new();
}

/// <summary>An answer key inside a pack (server-only, exactly like the pilot RESTRICTED_answer_keys file).</summary>
public sealed class PlacementPackKey
{
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("band")] public string Band { get; set; } = string.Empty;
    [JsonPropertyName("key_option_id")] public string KeyOptionId { get; set; } = string.Empty;
    [JsonPropertyName("authoring_letter")] public string AuthoringLetter { get; set; } = string.Empty;
    [JsonPropertyName("answer_text")] public string AnswerText { get; set; } = string.Empty;
    [JsonPropertyName("option_count")] public int OptionCount { get; set; }
    [JsonPropertyName("evidence_focus")] public string? EvidenceFocus { get; set; }
    [JsonPropertyName("rationale")] public string? Rationale { get; set; }
}

public sealed class PlacementPackFile
{
    [JsonPropertyName("pack_id")] public string PackId { get; set; } = string.Empty;
    [JsonPropertyName("version")] public string Version { get; set; } = "1";
    [JsonPropertyName("items")] public List<PlacementObjectiveItem> Items { get; set; } = new();
    [JsonPropertyName("reading_stimuli")] public List<PlacementReadingStimulus> ReadingStimuli { get; set; } = new();
    [JsonPropertyName("listening_stimuli")] public List<PlacementListeningStimulus> ListeningStimuli { get; set; } = new();
    [JsonPropertyName("writing_tasks")] public List<PlacementWritingTask> WritingTasks { get; set; } = new();
    [JsonPropertyName("speaking_tasks")] public List<PlacementSpeakingTask> SpeakingTasks { get; set; } = new();
    [JsonPropertyName("keys")] public Dictionary<string, PlacementPackKey> Keys { get; set; } = new();
    /// <summary>Produced-audio facts for Listening stimuli of this pack (duration). A stimulus without them
    /// (or without its mp3) is held back by the boot-time audio check, never served silent.</summary>
    [JsonPropertyName("media")] public Dictionary<string, PlacementMediaAsset> Media { get; set; } = new();
}

/// <summary>What happened to one pack at load time, shown on the admin page.</summary>
public sealed class PlacementPackReport
{
    [JsonPropertyName("pack_id")] public string PackId { get; set; } = string.Empty;
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("purpose")] public string? Purpose { get; set; }
    [JsonPropertyName("authored")] public string? Authored { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    /// <summary>"loaded" | "skipped".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "skipped";
    [JsonPropertyName("problems")] public List<string> Problems { get; set; } = new();
    /// <summary>LS / RD / RD_stimuli / LSN / LSN_stimuli / WRT / SPK counts of a loaded pack.</summary>
    [JsonPropertyName("counts")] public Dictionary<string, int> Counts { get; set; } = new();
    [JsonPropertyName("review")] public PlacementPackReview Review { get; set; } = new();
}

public static class PlacementPackLoader
{
    public const string IndexFileName = "index.json";
    private const int MaxPackFileBytes = 4 * 1024 * 1024;
    private const int MaxItemsPerPack = 500;
    private const int MaxProblemsPerPack = 40;

    /// <summary>The FeatureFlags key that switches one pack off (Enabled = false). An absent row means on.</summary>
    public static string FlagKeyFor(string packId) => "placement_pack_" + packId.Replace('-', '_');

    internal static bool IsPackId(string value)
    {
        if (value.Length < 3 || value.Length > 40) return false;
        foreach (var ch in value)
        {
            var ok = (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-';
            if (!ok) return false;
        }
        return true;
    }

    private static byte[] StripBom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes[3..] : bytes;

    private static string Sha256WithoutCarriageReturns(byte[] bytes)
    {
        var stripped = bytes.Where(b => b != (byte)'\r').ToArray();
        return Convert.ToHexString(SHA256.HashData(stripped)).ToLowerInvariant();
    }

    private static PlacementPackReport Skipped(string packId, string title, string problem)
    {
        var report = new PlacementPackReport { PackId = packId, Title = title, Status = "skipped" };
        report.Problems.Add(problem);
        return report;
    }

    /// <summary>Load every pack listed in packs/index.json into the bank. Never throws: a pack that fails
    /// any check is skipped whole and reported; the pilot bank is untouched.</summary>
    internal static List<PlacementPackReport> LoadInto(PlacementSeedBank bank, string rootDirectory)
    {
        var reports = new List<PlacementPackReport>();
        var indexPath = Path.Combine(rootDirectory, "packs", IndexFileName);
        if (!File.Exists(indexPath))
        {
            return reports;
        }

        PlacementPackIndex? index;
        try
        {
            index = JsonSerializer.Deserialize<PlacementPackIndex>(StripBom(File.ReadAllBytes(indexPath)), PlacementJson.Options);
        }
        catch (Exception ex)
        {
            reports.Add(Skipped("(index)", "Pack index", "packs/index.json could not be read: " + ex.GetType().Name));
            return reports;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in index?.Packs ?? new List<PlacementPackIndexEntry>())
        {
            var report = new PlacementPackReport
            {
                PackId = entry.PackId ?? string.Empty,
                Title = entry.Title ?? string.Empty,
                Purpose = entry.Purpose,
                Authored = entry.Authored,
                Author = entry.Author,
                Review = entry.Review ?? new PlacementPackReview(),
            };
            reports.Add(report);
            try
            {
                var pack = ReadPack(rootDirectory, entry, seen, report);
                if (pack == null)
                {
                    continue;
                }
                report.Problems.AddRange(Validate(pack, entry, bank));
                if (report.Problems.Count > 0)
                {
                    continue;
                }
                bank.MergePack(pack);
                report.Counts = CountsOf(pack);
                report.Status = "loaded";
            }
            catch (Exception ex)
            {
                report.Problems.Add("the pack could not be loaded: " + ex.GetType().Name);
                report.Status = "skipped";
            }
        }
        return reports;
    }

    private static Dictionary<string, int> CountsOf(PlacementPackFile pack)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["LS"] = pack.Items.Count(i => i.Module == PlacementModules.LanguageSystems),
            ["RD"] = pack.Items.Count(i => i.Module == PlacementModules.Reading),
            ["RD_stimuli"] = pack.ReadingStimuli.Count,
            ["LSN"] = pack.Items.Count(i => i.Module == PlacementModules.Listening),
            ["LSN_stimuli"] = pack.ListeningStimuli.Count,
            ["WRT"] = pack.WritingTasks.Count,
            ["SPK"] = pack.SpeakingTasks.Count,
        };
        return counts;
    }

    private static PlacementPackFile? ReadPack(
        string root,
        PlacementPackIndexEntry entry,
        HashSet<string> seen,
        PlacementPackReport report)
    {
        var id = entry.PackId ?? string.Empty;
        if (!IsPackId(id))
        {
            report.Problems.Add("pack_id must be 3 to 40 characters: lowercase letters, digits and hyphens");
            return null;
        }
        if (!seen.Add(id))
        {
            report.Problems.Add("pack_id is listed twice in the index");
            return null;
        }

        var fileName = entry.FileName ?? string.Empty;
        if (fileName.Length == 0 || fileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || fileName.Contains("..", StringComparison.Ordinal))
        {
            report.Problems.Add("the pack file name is not a plain file name");
            return null;
        }
        var path = Path.Combine(root, "packs", fileName);
        if (!File.Exists(path))
        {
            report.Problems.Add("the pack file " + fileName + " is missing");
            return null;
        }
        if (new FileInfo(path).Length > MaxPackFileBytes)
        {
            report.Problems.Add("the pack file is larger than 4 MB");
            return null;
        }

        var raw = File.ReadAllBytes(path);
        var actual = Sha256WithoutCarriageReturns(raw);
        var expected = (entry.Sha256 ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            report.Problems.Add("the pack file does not match its recorded SHA-256 (changed after it was recorded)");
            return null;
        }

        var pack = JsonSerializer.Deserialize<PlacementPackFile>(StripBom(raw), PlacementJson.Options);
        if (pack == null)
        {
            report.Problems.Add("the pack file is empty");
            return null;
        }
        pack.Items ??= new List<PlacementObjectiveItem>();
        pack.ReadingStimuli ??= new List<PlacementReadingStimulus>();
        pack.ListeningStimuli ??= new List<PlacementListeningStimulus>();
        pack.WritingTasks ??= new List<PlacementWritingTask>();
        pack.SpeakingTasks ??= new List<PlacementSpeakingTask>();
        pack.Keys ??= new Dictionary<string, PlacementPackKey>();
        pack.Media ??= new Dictionary<string, PlacementMediaAsset>();
        return pack;
    }

    /// <summary>Every check a pack must pass before any of it is served. Returns the problems found
    /// (empty = the pack is sound). Pure apart from reading the bank it will be merged into.</summary>
    internal static List<string> Validate(PlacementPackFile pack, PlacementPackIndexEntry entry, PlacementSeedBank bank)
    {
        var problems = new List<string>();
        void Problem(string text)
        {
            if (problems.Count < MaxProblemsPerPack) problems.Add(text);
        }

        if (!string.Equals(pack.PackId, entry.PackId, StringComparison.Ordinal))
        {
            Problem("pack_id in the file (" + pack.PackId + ") does not match the index (" + entry.PackId + ")");
        }
        if (pack.Items.Count + pack.ReadingStimuli.Count + pack.ListeningStimuli.Count + pack.WritingTasks.Count + pack.SpeakingTasks.Count == 0)
        {
            Problem("the pack holds no content");
        }
        if (pack.Items.Count > MaxItemsPerPack)
        {
            Problem("the pack holds more than " + MaxItemsPerPack.ToString(CultureInfo.InvariantCulture) + " items");
        }

        // Ids already used by the pilot bank or by an earlier pack.
        var takenItems = new HashSet<string>(
            bank.LsItems.Concat(bank.RdItems).Concat(bank.LsnItems).Select(i => i.ItemId), StringComparer.Ordinal);
        var takenStimuli = new HashSet<string>(
            bank.RdStimuli.Select(s => s.StimulusId).Concat(bank.LsnStimuli.Select(s => s.StimulusId)), StringComparer.Ordinal);
        var takenTasks = new HashSet<string>(
            bank.WritingTasks.Select(t => t.TaskId).Concat(bank.SpeakingTasks.Select(t => t.TaskId)), StringComparer.Ordinal);

        // ── Items and keys ──────────────────────────────────────────────────
        var itemsById = new Dictionary<string, PlacementObjectiveItem>(StringComparer.Ordinal);
        foreach (var item in pack.Items)
        {
            var id = item.ItemId ?? string.Empty;
            if (id.Length == 0 || id.Length > 64)
            {
                Problem("an item has no usable item_id");
                continue;
            }
            if (!itemsById.TryAdd(id, item))
            {
                Problem(id + ": item_id repeated inside the pack");
                continue;
            }
            if (takenItems.Contains(id))
            {
                Problem(id + ": item_id already used by the pilot bank or another pack");
            }

            // The module of an answer is read from the id prefix when it is submitted, so they must agree.
            var prefixOk = item.Module switch
            {
                PlacementModules.LanguageSystems => id.StartsWith("LS-", StringComparison.Ordinal),
                PlacementModules.Reading => id.StartsWith("RD-", StringComparison.Ordinal),
                PlacementModules.Listening => id.StartsWith("LSN-", StringComparison.Ordinal),
                _ => false,
            };
            if (!prefixOk)
            {
                Problem(id + ": module '" + item.Module + "' does not match the item_id prefix (LS-, RD-, LSN-)");
            }
            if (PlacementBands.Index(item.Band ?? string.Empty) < 0)
            {
                Problem(id + ": unknown band '" + item.Band + "'");
            }
            if (string.IsNullOrWhiteSpace(item.Stem) || item.Stem.Length > 600)
            {
                Problem(id + ": the stem is empty or too long");
            }

            var options = item.Options ?? new List<PlacementOption>();
            if (options.Count < 3 || options.Count > 5)
            {
                Problem(id + ": needs 3 to 5 options");
            }
            var optionIds = new HashSet<string>(StringComparer.Ordinal);
            var optionTexts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var option in options)
            {
                if (string.IsNullOrWhiteSpace(option.OptionId) || !optionIds.Add(option.OptionId))
                {
                    Problem(id + ": an option id is empty or repeated");
                }
                if (string.IsNullOrWhiteSpace(option.Text) || option.Text.Length > 300)
                {
                    Problem(id + ": an option text is empty or too long");
                }
                else if (!optionTexts.Add(option.Text.Trim()))
                {
                    Problem(id + ": two options have the same text");
                }
            }

            if (item.Module == PlacementModules.LanguageSystems)
            {
                if (!string.IsNullOrEmpty(item.StimulusId)) Problem(id + ": a Language Systems item has no stimulus");
                if (string.IsNullOrWhiteSpace(item.Construct)) Problem(id + ": a Language Systems item needs a construct");
            }
            else
            {
                if (string.IsNullOrEmpty(item.StimulusId)) Problem(id + ": a Reading or Listening item needs a stimulus_id");
                if (PlacementReportEnricher.SubskillFor(item.Module, item.EvidenceFocus) == null)
                {
                    Problem(id + ": evidence_focus '" + item.EvidenceFocus + "' maps to no sub-skill");
                }
            }

            if (!pack.Keys.TryGetValue(id, out var key))
            {
                Problem(id + ": no answer key");
                continue;
            }
            var keyed = options.FirstOrDefault(o => string.Equals(o.OptionId, key.KeyOptionId, StringComparison.Ordinal));
            if (keyed == null) Problem(id + ": the key is not one of the options");
            else if (!string.Equals(keyed.Text, key.AnswerText, StringComparison.Ordinal)) Problem(id + ": answer_text differs from the keyed option");
            if (!string.Equals(key.Band, item.Band, StringComparison.Ordinal)) Problem(id + ": the key band differs from the item band");
            if (!string.Equals(key.Module, item.Module, StringComparison.Ordinal)) Problem(id + ": the key module differs from the item module");
            if (key.OptionCount != options.Count) Problem(id + ": the key option_count differs from the options");
            if (string.IsNullOrWhiteSpace(key.Rationale)) Problem(id + ": the key has no rationale");
        }
        foreach (var keyId in pack.Keys.Keys)
        {
            if (!itemsById.ContainsKey(keyId)) Problem(keyId + ": a key without an item");
        }

        // ── Reading and Listening stimuli ───────────────────────────────────
        var stimulusIds = new HashSet<string>(StringComparer.Ordinal);
        var coveredItems = new HashSet<string>(StringComparer.Ordinal);

        void CheckStimulus(string module, string prefix, string stimulusId, string band, string text, int minWords, List<string> itemIds)
        {
            if (stimulusId.Length == 0 || stimulusId.Length > 64 || !stimulusId.StartsWith(prefix, StringComparison.Ordinal))
            {
                Problem("a stimulus id is empty or does not start with " + prefix);
                return;
            }
            if (takenStimuli.Contains(stimulusId) || !stimulusIds.Add(stimulusId)) Problem(stimulusId + ": stimulus_id already used");
            if (PlacementBands.Index(band ?? string.Empty) < 0) Problem(stimulusId + ": unknown band '" + band + "'");
            if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) Problem(stimulusId + ": the text is empty or too long");
            else if (text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length < minWords) Problem(stimulusId + ": the text is shorter than " + minWords.ToString(CultureInfo.InvariantCulture) + " words");
            if (itemIds.Count == 0) Problem(stimulusId + ": no items");
            foreach (var itemId in itemIds)
            {
                if (!itemsById.TryGetValue(itemId, out var linked))
                {
                    Problem(stimulusId + ": item " + itemId + " is not in the pack");
                    continue;
                }
                if (!string.Equals(linked.Module, module, StringComparison.Ordinal)) Problem(itemId + ": belongs to a different module than " + stimulusId);
                if (!string.Equals(linked.StimulusId, stimulusId, StringComparison.Ordinal)) Problem(itemId + ": its stimulus_id is not " + stimulusId);
                if (!string.Equals(linked.Band, band, StringComparison.Ordinal)) Problem(itemId + ": its band differs from " + stimulusId);
                if (!coveredItems.Add(itemId)) Problem(itemId + ": listed by two stimuli");
            }
        }

        foreach (var stimulus in pack.ReadingStimuli)
        {
            CheckStimulus(PlacementModules.Reading, "RD-", stimulus.StimulusId ?? string.Empty, stimulus.Band, stimulus.Text, 2, stimulus.ItemIds ?? new List<string>());
            if (string.IsNullOrWhiteSpace(stimulus.StimulusType)) Problem((stimulus.StimulusId ?? "a stimulus") + ": no stimulus_type");
        }
        foreach (var stimulus in pack.ListeningStimuli)
        {
            CheckStimulus(PlacementModules.Listening, "LSN-", stimulus.StimulusId ?? string.Empty, stimulus.Band, stimulus.Script, 3, stimulus.ItemIds ?? new List<string>());
            if (stimulus.SpeakerCount < 1) Problem((stimulus.StimulusId ?? "a stimulus") + ": speaker_count must be at least 1");
        }
        foreach (var item in pack.Items)
        {
            if (item.Module != PlacementModules.LanguageSystems && !string.IsNullOrEmpty(item.ItemId) && !coveredItems.Contains(item.ItemId))
            {
                Problem(item.ItemId + ": not listed by any stimulus of the pack");
            }
        }

        // ── Writing task sets ───────────────────────────────────────────────
        var baseTypesByRoute = bank.WritingTasks
            .Where(t => t.PackId == null && t.ScoredInWritingLevel)
            .GroupBy(t => t.Route, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(t => t.TaskType).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);
        var taskIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var task in pack.WritingTasks)
        {
            var taskId = task.TaskId ?? string.Empty;
            if (taskId.Length == 0 || taskId.Length > 64)
            {
                Problem("a Writing task has no usable task_id");
                continue;
            }
            if (takenTasks.Contains(taskId) || !taskIds.Add(taskId)) Problem(taskId + ": task_id already used");
            if (PlacementRoutes.Index(task.Route ?? string.Empty) < 0) Problem(taskId + ": unknown route '" + task.Route + "'");
            if (!task.ScoredInWritingLevel) Problem(taskId + ": a pack Writing task must be a scored task");
            if (string.IsNullOrWhiteSpace(task.Form) || string.Equals(task.Form, PlacementForms.Default, StringComparison.Ordinal))
            {
                Problem(taskId + ": an alternate task needs a form other than " + PlacementForms.Default);
            }
            if (string.IsNullOrWhiteSpace(task.Prompt) || task.Prompt.Length > 1500) Problem(taskId + ": the prompt is empty or too long");
            if (task.WordGuidance == null || task.WordGuidance.Min <= 0 || task.WordGuidance.Max < task.WordGuidance.Min)
            {
                Problem(taskId + ": word_guidance needs a positive min and a max of at least min");
            }
            if (task.Audio != null || !string.IsNullOrEmpty(task.AudioScript)) Problem(taskId + ": a scored Writing task has no audio");
        }
        foreach (var group in pack.WritingTasks.GroupBy(t => (t.Route ?? string.Empty) + "|" + (t.Form ?? string.Empty), StringComparer.Ordinal))
        {
            var parts = group.Key.Split('|');
            var route = parts[0];
            if (!baseTypesByRoute.TryGetValue(route, out var wanted))
            {
                Problem("form " + parts[1] + ": the pilot bank has no scored tasks on route '" + route + "' to match");
                continue;
            }
            var have = group.Select(t => t.TaskType).OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (!have.SequenceEqual(wanted, StringComparer.Ordinal))
            {
                Problem("form " + parts[1] + " on route " + route + " must hold exactly one task of each type: " + string.Join(", ", wanted));
            }
        }

        // ── Speaking task sets ──────────────────────────────────────────────
        // An alternate Speaking set is built exactly like the pilot's: per route the same eight tasks (type and
        // turn), each with the weight, delivery, spontaneity and scored traits of its pilot twin, so the
        // evidence rules never depend on the set. A pack ships no prompt recording: a task that is heard has a
        // script, and its clip is made and approved in the audio studio before the set is offered.
        var pilotSpeaking = bank.SpeakingTasks.Where(t => t.PackId == null).ToList();
        var speakingIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var task in pack.SpeakingTasks)
        {
            var taskId = task.TaskId ?? string.Empty;
            if (taskId.Length == 0 || taskId.Length > 64 || !taskId.StartsWith("SPK-", StringComparison.Ordinal))
            {
                Problem("a Speaking task has no usable task_id (it starts with SPK-)");
                continue;
            }
            if (takenTasks.Contains(taskId) || !speakingIds.Add(taskId)) Problem(taskId + ": task_id already used");
            if (PlacementRoutes.Index(task.Route ?? string.Empty) < 0)
            {
                Problem(taskId + ": unknown route '" + task.Route + "'");
                continue;
            }
            if (string.IsNullOrWhiteSpace(task.Form) || string.Equals(task.Form, PlacementForms.Default, StringComparison.Ordinal))
            {
                Problem(taskId + ": an alternate task needs a form other than " + PlacementForms.Default);
            }
            if (string.IsNullOrWhiteSpace(task.Prompt) || task.Prompt.Length > 1500) Problem(taskId + ": the prompt is empty or too long");
            if (string.IsNullOrWhiteSpace(task.TaskGroup)) Problem(taskId + ": the task needs a task_group");
            if (task.Audio != null) Problem(taskId + ": a pack Speaking task ships no recording (its clip is made and approved in the audio studio)");

            var twin = pilotSpeaking.FirstOrDefault(p =>
                string.Equals(p.Route, task.Route, StringComparison.Ordinal)
                && string.Equals(p.TaskType, task.TaskType, StringComparison.Ordinal)
                && p.Turn == task.Turn);
            if (twin == null)
            {
                Problem(taskId + ": the pilot bank has no '" + task.TaskType + "' task (turn "
                    + (task.Turn?.ToString(CultureInfo.InvariantCulture) ?? "none") + ") on route '" + task.Route + "' to match");
                continue;
            }
            if (Math.Abs(task.Weight - twin.Weight) > 1e-9) Problem(taskId + ": the weight differs from the pilot task of this type");
            if (!string.Equals(task.Delivery, twin.Delivery, StringComparison.Ordinal)) Problem(taskId + ": the delivery differs from the pilot task of this type");
            if (task.SpontaneousOrInteractive != twin.SpontaneousOrInteractive) Problem(taskId + ": spontaneous_or_interactive differs from the pilot task of this type");
            if (task.CandidateSeesText != twin.CandidateSeesText) Problem(taskId + ": candidate_sees_text differs from the pilot task of this type");
            if (!(task.TraitsScored ?? new List<string>()).SequenceEqual(twin.TraitsScored, StringComparer.Ordinal)) Problem(taskId + ": the scored traits differ from the pilot task of this type");

            switch (task.Delivery)
            {
                case "audio_only_repeat":
                    if (string.IsNullOrWhiteSpace(task.AudioScript) || task.AudioScript.Length > 600) Problem(taskId + ": a heard-only task needs an audio_script of at most 600 characters");
                    break;
                case "audio_then_speak":
                    if (string.IsNullOrWhiteSpace(task.AudioScript) || task.AudioScript.Length > 600) Problem(taskId + ": a retell task needs an audio_script of at most 600 characters");
                    else if (!task.Prompt.Contains(task.AudioScript, StringComparison.Ordinal)) Problem(taskId + ": the prompt must quote the audio_script, so the script can be taken out of what the candidate reads");
                    break;
                case "interlocutor_audio_then_speak":
                    if (string.IsNullOrWhiteSpace(task.InterlocutorLine) || task.InterlocutorLine.Length > 600) Problem(taskId + ": an interaction turn needs an interlocutor_line of at most 600 characters");
                    break;
            }
        }
        foreach (var group in pack.SpeakingTasks
                     .Where(t => PlacementRoutes.Index(t.Route ?? string.Empty) >= 0)
                     .GroupBy(t => t.Route + "|" + (t.Form ?? string.Empty), StringComparer.Ordinal))
        {
            var parts = group.Key.Split('|');
            var route = parts[0];
            string Shape(string taskType, int? turn) => taskType + "|" + (turn?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            var wanted = pilotSpeaking
                .Where(p => string.Equals(p.Route, route, StringComparison.Ordinal))
                .Select(p => Shape(p.TaskType, p.Turn))
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            var have = group.Select(t => Shape(t.TaskType, t.Turn)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (!have.SequenceEqual(wanted, StringComparer.Ordinal))
            {
                Problem("Speaking form " + parts[1] + " on route " + route + " must hold exactly the pilot's tasks: " + string.Join(", ", wanted));
                continue;
            }
            // The two interaction turns are one independent piece of evidence (one group); every other task is its own.
            var byGroup = group.GroupBy(t => t.TaskGroup ?? string.Empty, StringComparer.Ordinal).ToList();
            var shared = byGroup.Where(g => g.Count() > 1).ToList();
            var sharedOk = shared.Count == 1
                && shared[0].Count() == 2
                && shared[0].All(t => string.Equals(t.TaskType, "simulated_interaction", StringComparison.Ordinal))
                && byGroup.Count == group.Count() - 1;
            if (!sharedOk)
            {
                Problem("Speaking form " + parts[1] + " on route " + route + ": the two interaction turns must share one task_group and every other task needs its own");
            }
        }

        foreach (var pair in pack.Media)
        {
            if (!stimulusIds.Contains(pair.Key)) Problem(pair.Key + ": media for a stimulus that is not in the pack");
            else if (pair.Value == null || pair.Value.DurationSec <= 0.0) Problem(pair.Key + ": media needs a positive duration_sec");
        }

        return problems;
    }
}

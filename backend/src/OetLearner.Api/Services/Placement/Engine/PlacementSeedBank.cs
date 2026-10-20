using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.Placement.Engine;

public sealed class PlacementEnemyGroup
{
    [JsonPropertyName("family")] public string Family { get; set; } = string.Empty;
    [JsonPropertyName("severity")] public string? Severity { get; set; }
    [JsonPropertyName("members")] public List<string> Members { get; set; } = new();
}

/// <summary>
/// The approved pilot item bank, loaded once from the files shipped under
/// <c>Data/Placement</c> (seed JSON, answer keys, produced prompt/stimulus audio).
/// Everything is read-only after load except the in-memory exposure ledger (the
/// §13 exposure-aware selection signal, per process by design).
///
/// Boot never fails because of the bank: a missing or corrupt file leaves the bank
/// empty with a load error, so the readiness gate refuses new sessions and the
/// rest of the API keeps serving.
/// </summary>
public sealed class PlacementSeedBank
{
    public string RootDirectory { get; private set; } = string.Empty;
    public string? LoadError { get; private set; }

    public List<PlacementObjectiveItem> LsItems { get; private set; } = new();
    public List<PlacementReadingStimulus> RdStimuli { get; private set; } = new();
    public List<PlacementObjectiveItem> RdItems { get; private set; } = new();
    public List<PlacementListeningStimulus> LsnStimuli { get; private set; } = new();
    public List<PlacementObjectiveItem> LsnItems { get; private set; } = new();
    public Dictionary<string, PlacementRestrictedKey> RestrictedKeys { get; private set; } = new(StringComparer.Ordinal);
    public List<PlacementSpeakingTask> SpeakingTasks { get; private set; } = new();
    public List<PlacementWritingTask> WritingTasks { get; private set; } = new();
    public List<PlacementEnemyGroup> EnemyGroups { get; private set; } = new();
    public Dictionary<string, PlacementMediaAsset> MediaManifest { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>Approved routing-ruleset version ("unknown" when unreadable).</summary>
    public string RulesetVersion { get; private set; } = "unknown";

    /// <summary>True when every file listed in the seed manifest re-hashes to its recorded SHA-256.</summary>
    public bool ManifestChecksumsOk { get; private set; }

    /// <summary>Stimulus ids skipped by delivery because the boot-time audio health check failed them.</summary>
    public HashSet<string> ExcludedStimuli { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>What happened to each content pack at load time (loaded, or skipped with the reasons).</summary>
    public List<PlacementPackReport> PackReports { get; private set; } = new();

    // The exposure ledger: how often each item has been served. It is seeded from the persisted attempts
    // by PlacementExposureWorker (so a deploy or a second slot does not start from zero) and bumped live
    // by delivery in between. Selection prefers the least exposed item, so this is only an ordering signal.
    private volatile ConcurrentDictionary<string, int> _exposure = new(StringComparer.Ordinal);
    private volatile int _exposureSessions;
    private DateTimeOffset? _exposureRefreshedAt;
    private Dictionary<string, PlacementObjectiveItem> _itemIndex = new(StringComparer.Ordinal);

    public static readonly string[] AllBands = PlacementBands.All;

    public int ExposureOf(string itemId) => _exposure.TryGetValue(itemId, out var n) ? n : 0;

    public void BumpExposure(string itemId) => _exposure.AddOrUpdate(itemId, 1, (_, n) => n + 1);

    /// <summary>Replace the ledger with counts rebuilt from the persisted attempts of the last
    /// <paramref name="sessions"/> sessions.</summary>
    public void SetExposureBaseline(IReadOnlyDictionary<string, int> counts, int sessions, DateTimeOffset refreshedAt)
    {
        var next = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in counts)
        {
            next[pair.Key] = pair.Value;
        }
        _exposure = next;
        _exposureSessions = sessions;
        _exposureRefreshedAt = refreshedAt;
    }

    /// <summary>Sessions the ledger was last rebuilt from (0 until the first refresh).</summary>
    public int ExposureSessions => _exposureSessions;

    public DateTimeOffset? ExposureRefreshedAt => _exposureRefreshedAt;

    public IReadOnlyDictionary<string, int> ExposureSnapshot() => new Dictionary<string, int>(_exposure, StringComparer.Ordinal);

    /// <summary>Add a validated pack to the bank (called by <see cref="PlacementPackLoader"/> only, before
    /// the bank is published, so nothing reads it while it grows).</summary>
    internal void MergePack(PlacementPackFile pack)
    {
        foreach (var item in pack.Items)
        {
            item.PackId = pack.PackId;
            if (item.Module == PlacementModules.LanguageSystems) LsItems.Add(item);
            else if (item.Module == PlacementModules.Reading) RdItems.Add(item);
            else if (item.Module == PlacementModules.Listening) LsnItems.Add(item);
        }
        foreach (var stimulus in pack.ReadingStimuli)
        {
            stimulus.PackId = pack.PackId;
            RdStimuli.Add(stimulus);
        }
        foreach (var stimulus in pack.ListeningStimuli)
        {
            stimulus.PackId = pack.PackId;
            LsnStimuli.Add(stimulus);
        }
        foreach (var task in pack.WritingTasks)
        {
            task.PackId = pack.PackId;
            WritingTasks.Add(task);
        }
        foreach (var task in pack.SpeakingTasks)
        {
            task.PackId = pack.PackId;
            SpeakingTasks.Add(task);
        }
        foreach (var pair in pack.Keys)
        {
            var key = pair.Value;
            RestrictedKeys[pair.Key] = new PlacementRestrictedKey
            {
                ItemId = pair.Key,
                Module = key.Module,
                Band = key.Band,
                KeyOptionId = key.KeyOptionId,
                AuthoringLetter = key.AuthoringLetter,
                AnswerText = key.AnswerText,
                OptionCount = key.OptionCount,
                EvidenceFocus = key.EvidenceFocus,
                Rationale = key.Rationale,
            };
        }
        foreach (var pair in pack.Media)
        {
            MediaManifest[pair.Key] = pair.Value;
        }
    }

    public PlacementObjectiveItem? FindItem(string itemId) =>
        _itemIndex.TryGetValue(itemId, out var item) ? item : null;

    public IReadOnlyList<PlacementObjectiveItem> ItemsFor(string module) => module switch
    {
        PlacementModules.LanguageSystems => LsItems,
        PlacementModules.Reading => RdItems,
        PlacementModules.Listening => LsnItems,
        _ => Array.Empty<PlacementObjectiveItem>(),
    };

    /// <summary>Full path of the produced mp3 for a stimulus or Speaking-task id, or null.</summary>
    public string? Mp3PathFor(string assetId)
    {
        if (string.IsNullOrEmpty(RootDirectory) || assetId.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || assetId.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }
        var folder = assetId.StartsWith("LSN-", StringComparison.Ordinal) ? "stimuli" : "prompts";
        var path = Path.Combine(RootDirectory, "audio", folder, assetId, "v1.mp3");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Assessment-readiness problems with the bank, human-readable. An
    /// empty list means the engine may start real sessions: every band has at
    /// least one deliverable unit per module, the answer keys are present and the
    /// manifest checksums verified.</summary>
    public List<string> ReadinessProblems()
    {
        var problems = new List<string>();
        if (LoadError != null) problems.Add("seed bank could not be loaded: " + LoadError);
        if (LsItems.Count == 0) problems.Add("LS item bank is empty");
        if (RdItems.Count == 0 || RdStimuli.Count == 0) problems.Add("RD item bank is empty");
        if (LsnItems.Count == 0 || LsnStimuli.Count == 0) problems.Add("LSN item bank is empty");
        if (RestrictedKeys.Count == 0) problems.Add("restricted answer keys are missing");
        if (SpeakingTasks.Count == 0) problems.Add("speaking task bank is empty");
        if (WritingTasks.Count == 0) problems.Add("writing task bank is empty");
        foreach (var band in AllBands)
        {
            if (!LsItems.Any(i => i.Band == band)) problems.Add($"no LS item at band {band}");
            if (!RdStimuli.Any(s => s.Band == band)) problems.Add($"no RD stimulus at band {band}");
            if (!LsnStimuli.Any(s => s.Band == band)) problems.Add($"no LSN stimulus at band {band}");
        }
        if (!ManifestChecksumsOk)
        {
            problems.Add("seed manifest checksum verification failed - bank on disk is not the approved bank");
        }
        return problems;
    }

    /// <summary>Boot-time Listening audio health (D-031): a stimulus is deliverable
    /// only when its manifest entry has duration above 0 and its mp3 exists and is
    /// non-empty. Returns how many stimuli were excluded.</summary>
    public int ApplyListeningAudioHealth()
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in LsnStimuli)
        {
            if (!MediaManifest.TryGetValue(s.StimulusId, out var asset) || asset.DurationSec <= 0.0)
            {
                excluded.Add(s.StimulusId);
                continue;
            }
            var path = Mp3PathFor(s.StimulusId);
            if (path == null || new FileInfo(path).Length == 0)
            {
                excluded.Add(s.StimulusId);
            }
        }
        ExcludedStimuli = excluded;
        return excluded.Count;
    }

    // ── Loading ──────────────────────────────────────────────────────────────

    /// <summary>The first candidate root that holds a seed manifest.</summary>
    public static string? LocateRoot(params string?[] candidates)
    {
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            if (File.Exists(Path.Combine(c, "seed", "manifest.json"))) return c;
        }
        return null;
    }

    public static PlacementSeedBank LoadOrEmpty(string? rootDirectory)
    {
        var bank = new PlacementSeedBank { RootDirectory = rootDirectory ?? string.Empty };
        if (string.IsNullOrEmpty(rootDirectory))
        {
            bank.LoadError = "Data/Placement was not found next to the application";
            return bank;
        }

        try
        {
            bank.LoadFromDirectory(rootDirectory);
        }
        catch (Exception ex)
        {
            bank = new PlacementSeedBank { RootDirectory = rootDirectory, LoadError = ex.GetType().Name + ": " + ex.Message };
        }
        return bank;
    }

    private static byte[] ReadBytes(string path)
    {
        var bytes = File.ReadAllBytes(path);
        // Strip a UTF-8 BOM: System.Text.Json rejects it.
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return bytes[3..];
        }
        return bytes;
    }

    private static JsonDocument ReadJson(string path) => JsonDocument.Parse(ReadBytes(path));

    private static List<T> ReadList<T>(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var el) || el.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"missing array '{property}'");
        }
        return el.Deserialize<List<T>>(PlacementJson.Options) ?? new List<T>();
    }

    private void LoadFromDirectory(string root)
    {
        var seedDir = Path.Combine(root, "seed");
        var (ruleset, checksumsOk) = LoadManifest(seedDir);
        RulesetVersion = ruleset;
        ManifestChecksumsOk = checksumsOk;

        using (var ls = ReadJson(Path.Combine(seedDir, "language_systems.json")))
        {
            LsItems = ReadList<PlacementObjectiveItem>(ls.RootElement, "items");
        }

        using (var rd = ReadJson(Path.Combine(seedDir, "reading.json")))
        {
            RdStimuli = ReadList<PlacementReadingStimulus>(rd.RootElement, "stimuli");
            RdItems = ReadList<PlacementObjectiveItem>(rd.RootElement, "items");
        }

        using (var lsn = ReadJson(Path.Combine(seedDir, "listening.json")))
        {
            LsnStimuli = ReadList<PlacementListeningStimulus>(lsn.RootElement, "stimuli");
            LsnItems = ReadList<PlacementObjectiveItem>(lsn.RootElement, "items");
        }

        using (var keys = ReadJson(Path.Combine(seedDir, "RESTRICTED_answer_keys.json")))
        {
            if (!keys.RootElement.TryGetProperty("keys", out var keyMap) || keyMap.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("missing object 'keys'");
            }
            var restricted = new Dictionary<string, PlacementRestrictedKey>(StringComparer.Ordinal);
            foreach (var prop in keyMap.EnumerateObject())
            {
                var d = prop.Value;
                restricted[prop.Name] = new PlacementRestrictedKey
                {
                    ItemId = prop.Name,
                    Module = StringOf(d, "module"),
                    Band = StringOf(d, "band"),
                    KeyOptionId = StringOf(d, "key_option_id"),
                    AuthoringLetter = StringOf(d, "authoring_letter"),
                    AnswerText = StringOf(d, "answer_text"),
                    OptionCount = d.TryGetProperty("option_count", out var oc) && oc.ValueKind == JsonValueKind.Number ? oc.GetInt32() : 0,
                    EvidenceFocus = NullableStringOf(d, "evidence_focus"),
                    Rationale = NullableStringOf(d, "rationale"),
                };
            }
            RestrictedKeys = restricted;
        }

        using (var spk = ReadJson(Path.Combine(seedDir, "speaking_tasks.json")))
        {
            SpeakingTasks = ReadList<PlacementSpeakingTask>(spk.RootElement, "tasks");
        }

        using (var wrt = ReadJson(Path.Combine(seedDir, "writing_tasks.json")))
        {
            WritingTasks = ReadList<PlacementWritingTask>(wrt.RootElement, "tasks");
        }

        // The file's array is `groups`: a missing key is a load error, never a
        // silent empty list that would disable conflict logging.
        using (var eg = ReadJson(Path.Combine(seedDir, "enemy_groups.json")))
        {
            EnemyGroups = ReadList<PlacementEnemyGroup>(eg.RootElement, "groups");
        }

        MediaManifest = LoadMediaManifest(Path.Combine(root, "media_manifest.json"));

        // Optional content packs (blueprint coverage, parallel forms). Each is validated as a whole and
        // skipped whole when anything is wrong; this can never fail the pilot bank or the readiness gate.
        try
        {
            PackReports = PlacementPackLoader.LoadInto(this, root);
        }
        catch (Exception ex)
        {
            PackReports = new List<PlacementPackReport>
            {
                new PlacementPackReport
                {
                    PackId = "(packs)",
                    Title = "Content packs",
                    Status = "skipped",
                    Problems = new List<string> { "the packs could not be loaded: " + ex.GetType().Name },
                },
            };
        }

        var index = new Dictionary<string, PlacementObjectiveItem>(StringComparer.Ordinal);
        foreach (var item in LsItems.Concat(RdItems).Concat(LsnItems))
        {
            index[item.ItemId] = item;
        }
        _itemIndex = index;

        ApplyListeningAudioHealth();
    }

    private static string StringOf(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static string? NullableStringOf(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Dictionary<string, PlacementMediaAsset> LoadMediaManifest(string path)
    {
        var map = new Dictionary<string, PlacementMediaAsset>(StringComparer.Ordinal);
        if (!File.Exists(path)) return map;
        using var doc = ReadJson(path);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return map;
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            var asset = prop.Value.Deserialize<PlacementMediaAsset>(PlacementJson.Options);
            if (asset != null) map[prop.Name] = asset;
        }
        return map;
    }

    /// <summary>Load the seed manifest and verify every listed file re-hashes to
    /// its recorded SHA-256. Hashed with carriage returns removed so a Windows
    /// checkout (CRLF) cannot false-fail against the LF hashes recorded at
    /// authoring time; any real content edit still changes the hash.</summary>
    private static (string RulesetVersion, bool ChecksumsOk) LoadManifest(string seedDir)
    {
        var manifestPath = Path.Combine(seedDir, "manifest.json");
        if (!File.Exists(manifestPath)) return ("unknown", false);

        using var manifest = ReadJson(manifestPath);
        var rulesetVersion = "unknown";
        var rulesetPath = Path.Combine(seedDir, "routing_ruleset_v2beta.json");
        if (File.Exists(rulesetPath))
        {
            using var ruleset = ReadJson(rulesetPath);
            if (ruleset.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
            {
                rulesetVersion = v.GetString() ?? "unknown";
            }
        }
        else if (manifest.RootElement.TryGetProperty("version", out var mv) && mv.ValueKind == JsonValueKind.String)
        {
            rulesetVersion = mv.GetString() ?? "unknown";
        }

        if (!manifest.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Object)
        {
            return (rulesetVersion, false);
        }

        var ok = true;
        foreach (var file in files.EnumerateObject())
        {
            if (file.Value.ValueKind != JsonValueKind.String)
            {
                ok = false;
                break;
            }
            var expected = (file.Value.GetString() ?? string.Empty).ToLowerInvariant();
            var path = Path.Combine(seedDir, file.Name);
            if (!File.Exists(path))
            {
                ok = false;
                continue;
            }
            var bytes = File.ReadAllBytes(path).Where(b => b != (byte)'\r').ToArray();
            var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                ok = false;
            }
        }
        return (rulesetVersion, ok);
    }
}

/// <summary>Singleton holder: the bank loads on first use (thread-safe) so API
/// boot never pays for, or fails on, the item bank.</summary>
public sealed class PlacementSeedBankProvider
{
    private readonly Lazy<PlacementSeedBank> _bank;

    public PlacementSeedBankProvider(IWebHostEnvironment environment, ILogger<PlacementSeedBankProvider> logger)
    {
        _bank = new Lazy<PlacementSeedBank>(() =>
        {
            var root = PlacementSeedBank.LocateRoot(
                Path.Combine(environment.ContentRootPath, "Data", "Placement"),
                Path.Combine(AppContext.BaseDirectory, "Data", "Placement"));
            var bank = PlacementSeedBank.LoadOrEmpty(root);
            if (bank.LoadError != null)
            {
                logger.LogError("Placement item bank failed to load: {Error}", bank.LoadError);
            }
            else
            {
                logger.LogInformation(
                    "Placement item bank loaded: {Ls} LS, {Rd} RD, {Lsn} LSN items, {Spk} SPK, {Wrt} WRT tasks, {Keys} keys, checksums_ok={Ok}, {Excluded} audio-excluded stimuli",
                    bank.LsItems.Count, bank.RdItems.Count, bank.LsnItems.Count, bank.SpeakingTasks.Count,
                    bank.WritingTasks.Count, bank.RestrictedKeys.Count, bank.ManifestChecksumsOk, bank.ExcludedStimuli.Count);
            }
            return bank;
        }, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public PlacementSeedBank Bank => _bank.Value;
}

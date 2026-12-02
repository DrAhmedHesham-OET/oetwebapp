using System.Text.Json;
using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Native placement engine — shared models.
//
// The General English Placement Assessment (GEPA) engine was merged into the
// OET API (owner directive 2026-10-20). This file is the single contract every
// engine module compiles against: the seed item bank, the persisted session
// state, the candidate-facing delivery units and the result report.
//
// JSON: the persisted session and every wire body use PlacementJson.Options
// (snake_case by default). Properties whose wire name differs carry an explicit
// [JsonPropertyName]; the result report keeps the camelCase spellings the
// learner app already reads (canDo, growthAreas, confidenceReasons ...).
// Bands and routes are plain strings ("Pre-A1" ... "C2", "PreA1-A1" ... "C1-C2")
// so seed files, stored state and wire bodies never need a converter.
// ─────────────────────────────────────────────────────────────────────────────

public static class PlacementJson
{
    /// <summary>One options instance for state, wire bodies and seed files.
    /// Null members are written (the learner app distinguishes null from absent
    /// on delivery units); reads are case-insensitive.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    public static JsonDocument ToDocument<T>(T value) => JsonSerializer.SerializeToDocument(value, Options);
}

/// <summary>CEFR bands the placement can report, lowest first.</summary>
public static class PlacementBands
{
    public const string PreA1 = "Pre-A1";
    public const string A1 = "A1";
    public const string A2 = "A2";
    public const string B1 = "B1";
    public const string B2 = "B2";
    public const string C1 = "C1";
    public const string C2 = "C2";

    public static readonly string[] All = { PreA1, A1, A2, B1, B2, C1, C2 };

    public static int Index(string band)
    {
        for (var i = 0; i < All.Length; i++)
        {
            if (string.Equals(All[i], band, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    public static string? FromIndex(int index) => index >= 0 && index < All.Length ? All[index] : null;

    /// <summary>The band below, or null at Pre-A1.</summary>
    public static string? Prev(string band)
    {
        var i = Index(band);
        return i <= 0 ? null : All[i - 1];
    }

    /// <summary>The band above, or null at C2.</summary>
    public static string? Next(string band)
    {
        var i = Index(band);
        return i < 0 || i >= All.Length - 1 ? null : All[i + 1];
    }
}

/// <summary>The six two-band productive routes, lowest first.</summary>
public static class PlacementRoutes
{
    public const string PreA1A1 = "PreA1-A1";
    public const string A1A2 = "A1-A2";
    public const string A2B1 = "A2-B1";
    public const string B1B2 = "B1-B2";
    public const string B2C1 = "B2-C1";
    public const string C1C2 = "C1-C2";

    public static readonly string[] All = { PreA1A1, A1A2, A2B1, B1B2, B2C1, C1C2 };

    public static int Index(string route)
    {
        for (var i = 0; i < All.Length; i++)
        {
            if (string.Equals(All[i], route, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    public static string? FromIndex(int index) => index >= 0 && index < All.Length ? All[index] : null;

    public static string LowerBand(string route) => PlacementBands.FromIndex(Math.Max(0, Index(route))) ?? PlacementBands.B1;

    public static string UpperBand(string route) => PlacementBands.FromIndex(Math.Max(0, Index(route)) + 1) ?? PlacementBands.B2;
}

/// <summary>Task sets of the productive parts. The pilot bank is set "A"; an alternate complete set of a
/// route's tasks (set "B", ...) comes from a content pack so a retest does not meet the same tasks.</summary>
public static class PlacementForms
{
    public const string Default = "A";
}

public static class PlacementModules
{
    public const string LanguageSystems = "LS";
    public const string Reading = "RD";
    public const string Listening = "LSN";
    public const string Speaking = "SPK";
    public const string Writing = "WRT";

    public static bool IsObjective(string module) =>
        module == LanguageSystems || module == Reading || module == Listening;
}

/// <summary>The assessment METHOD a result was produced under. The routing ruleset
/// (<see cref="PlacementSeedBank.RulesetVersion"/>) is unchanged; this version covers the
/// productive rubric: 2.0.0-beta scored five Speaking and five Writing traits (coherence
/// folded into communication, cohesion into organisation, register into mechanics_register);
/// 2.1.0-beta scores the six traits the owner's closure specification requires. A session
/// is stamped with the method it started under, a rating with the rubric it was scored
/// under, and a finished result is never re-derived under a newer method.</summary>
public static class PlacementMethod
{
    /// <summary>Five-trait rubric (sessions and ratings created before 2026-10-20).</summary>
    public const string LegacyVersion = "2.0.0-beta";

    /// <summary>Six-trait rubric.</summary>
    public const string Version = "2.1.0-beta";

    public static bool IsLegacy(string? version) =>
        string.IsNullOrWhiteSpace(version) || string.Equals(version, LegacyVersion, StringComparison.Ordinal);
}

public static class PlacementTraits
{
    /// <summary>Speaking rubric traits (six, method 2.1.0-beta): intelligibility, fluency,
    /// grammar, vocabulary, coherence, communication / task fulfilment.</summary>
    public static readonly string[] Speaking = { "intelligibility", "fluency", "grammar", "vocabulary", "coherence", "communication" };

    /// <summary>Writing rubric traits (six, method 2.1.0-beta): task fulfilment,
    /// organisation, cohesion, grammar, vocabulary, register.</summary>
    public static readonly string[] Writing = { "task_fulfilment", "organisation", "cohesion", "grammar", "vocabulary", "register" };

    /// <summary>The five Speaking traits of method 2.0.0-beta (older stored ratings).</summary>
    public static readonly string[] SpeakingLegacy = { "intelligibility", "fluency", "grammar", "vocabulary", "communication" };

    /// <summary>The five Writing traits of method 2.0.0-beta (older stored ratings).</summary>
    public static readonly string[] WritingLegacy = { "task_fulfilment", "organisation", "grammar", "vocabulary", "mechanics_register" };

    /// <summary>Traits a usable automated rating must carry for the evidence rules to read it
    /// honestly (the rules gate on these). A rating missing one of them is held and
    /// retried instead of being topped up with an invented number.</summary>
    public static readonly string[] SpeakingCore = { "intelligibility", "fluency", "grammar", "vocabulary", "communication" };

    public static readonly string[] WritingCore = { "task_fulfilment", "organisation", "grammar", "vocabulary" };

    /// <summary>Highest score on one trait: whole numbers 0..5.</summary>
    public const int ScoreMax = 5;

    /// <summary>The trait set a NEW rating or human score uses.</summary>
    public static string[] ForModule(string module) => module switch
    {
        PlacementModules.Speaking => Speaking,
        PlacementModules.Writing => Writing,
        _ => Array.Empty<string>(),
    };

    /// <summary>The trait set a rating was scored under, chosen by its rubric version.</summary>
    public static string[] ForRating(string module, string? rubricVersion)
    {
        if (!PlacementMethod.IsLegacy(rubricVersion)) return ForModule(module);
        return module switch
        {
            PlacementModules.Speaking => SpeakingLegacy,
            PlacementModules.Writing => WritingLegacy,
            _ => Array.Empty<string>(),
        };
    }

    public static string[] CoreForModule(string module) => module switch
    {
        PlacementModules.Speaking => SpeakingCore,
        PlacementModules.Writing => WritingCore,
        _ => Array.Empty<string>(),
    };
}

// ── Seed item bank ───────────────────────────────────────────────────────────

public sealed class PlacementOption
{
    [JsonPropertyName("option_id")] public string OptionId { get; set; } = string.Empty;
    [JsonPropertyName("text")] public string Text { get; set; } = string.Empty;
}

public sealed class PlacementObjectiveItem
{
    [JsonPropertyName("item_id")] public string ItemId { get; set; } = string.Empty;
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("band")] public string Band { get; set; } = string.Empty;
    [JsonPropertyName("stem")] public string Stem { get; set; } = string.Empty;
    [JsonPropertyName("options")] public List<PlacementOption> Options { get; set; } = new();
    [JsonPropertyName("construct")] public string? Construct { get; set; }
    [JsonPropertyName("evidence_focus")] public string? EvidenceFocus { get; set; }
    [JsonPropertyName("domain")] public string? Domain { get; set; }
    [JsonPropertyName("topic_family")] public string? TopicFamily { get; set; }
    [JsonPropertyName("locator_candidate")] public bool LocatorCandidate { get; set; }
    [JsonPropertyName("stimulus_id")] public string? StimulusId { get; set; }
    /// <summary>The content pack this item came from; null for the pilot bank. Set by the pack loader,
    /// never read from JSON.</summary>
    [JsonIgnore] public string? PackId { get; set; }
}

public sealed class PlacementReadingStimulus
{
    [JsonPropertyName("stimulus_id")] public string StimulusId { get; set; } = string.Empty;
    [JsonPropertyName("band")] public string Band { get; set; } = string.Empty;
    [JsonPropertyName("stimulus_type")] public string StimulusType { get; set; } = string.Empty;
    [JsonPropertyName("domain")] public string? Domain { get; set; }
    [JsonPropertyName("topic_family")] public string? TopicFamily { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = string.Empty;
    [JsonPropertyName("word_count")] public int WordCount { get; set; }
    [JsonPropertyName("item_ids")] public List<string> ItemIds { get; set; } = new();
    /// <summary>The content pack this stimulus came from; null for the pilot bank.</summary>
    [JsonIgnore] public string? PackId { get; set; }
}

/// <summary>Listening stimulus, admin shape: the script (<c>text</c>) is server-only.</summary>
public sealed class PlacementListeningStimulus
{
    [JsonPropertyName("stimulus_id")] public string StimulusId { get; set; } = string.Empty;
    [JsonPropertyName("band")] public string Band { get; set; } = string.Empty;
    [JsonPropertyName("speaker_count")] public int SpeakerCount { get; set; }
    [JsonPropertyName("domain")] public string? Domain { get; set; }
    [JsonPropertyName("topic_family")] public string? TopicFamily { get; set; }
    [JsonPropertyName("item_ids")] public List<string> ItemIds { get; set; } = new();
    [JsonPropertyName("text")] public string Script { get; set; } = string.Empty;
    [JsonPropertyName("speakers")] public string? Speakers { get; set; }
    [JsonPropertyName("target_wpm")] public int TargetWpm { get; set; }
    [JsonPropertyName("word_count")] public int WordCount { get; set; }
    [JsonPropertyName("est_duration_sec")] public double EstDurationSec { get; set; }
    /// <summary>The content pack this stimulus came from; null for the pilot bank.</summary>
    [JsonIgnore] public string? PackId { get; set; }
}

public sealed class PlacementTaskAudio
{
    [JsonPropertyName("storagePath")] public string StoragePath { get; set; } = string.Empty;
    [JsonPropertyName("durationSec")] public double DurationSec { get; set; }
}

/// <summary>A Speaking task. Serialised straight to the candidate AFTER the
/// server-only fields (<see cref="AudioScript"/>, <see cref="InterlocutorLine"/>)
/// are nulled, exactly like the original engine's candidate view.</summary>
public sealed class PlacementSpeakingTask
{
    [JsonPropertyName("task_id")] public string TaskId { get; set; } = string.Empty;
    [JsonPropertyName("route")] public string Route { get; set; } = string.Empty;
    [JsonPropertyName("task_type")] public string TaskType { get; set; } = string.Empty;
    [JsonPropertyName("task_group")] public string TaskGroup { get; set; } = string.Empty;
    [JsonPropertyName("turn")] public int? Turn { get; set; }
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("prompt")] public string Prompt { get; set; } = string.Empty;
    [JsonPropertyName("candidate_sees_text")] public bool CandidateSeesText { get; set; }
    [JsonPropertyName("delivery")] public string Delivery { get; set; } = string.Empty;
    [JsonPropertyName("audio_script")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AudioScript { get; set; }
    [JsonPropertyName("interlocutor_line")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InterlocutorLine { get; set; }
    [JsonPropertyName("audio")] public PlacementTaskAudio? Audio { get; set; }
    [JsonPropertyName("weight")] public double Weight { get; set; }
    [JsonPropertyName("spontaneous_or_interactive")] public bool SpontaneousOrInteractive { get; set; }
    [JsonPropertyName("traits_scored")] public List<string> TraitsScored { get; set; } = new();
    [JsonPropertyName("topic_family")] public string? TopicFamily { get; set; }
    /// <summary>Which complete set of the route's eight tasks this one belongs to: the pilot bank is "A"
    /// (null reads as "A"); an alternate set comes from a content pack, so a retest is asked different
    /// questions. A session is served ONE set, so the task types, weights and evidence rules are
    /// unchanged. Never sent to the candidate.</summary>
    [JsonPropertyName("form")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Form { get; set; }
    /// <summary>The content pack this task came from; null for the pilot bank.</summary>
    [JsonIgnore] public string? PackId { get; set; }
    [JsonPropertyName("prepSeconds")] public int PrepSeconds { get; set; } = 15;
    [JsonPropertyName("maxSpeakSeconds")] public int MaxSpeakSeconds { get; set; } = 45;
    [JsonPropertyName("allowsRerecord")] public bool AllowsRerecord { get; set; } = true;
    /// <summary>Recording attempts this candidate may make for the task (brief P0: 2).</summary>
    [JsonPropertyName("maxAttempts")] public int MaxAttempts { get; set; } = PlacementLimits.SpeakingMaxAttempts;
    /// <summary>Recording attempts already made (candidate view only).</summary>
    [JsonPropertyName("attemptsUsed")] public int AttemptsUsed { get; set; }
    /// <summary>Storage path of the most recent stored recording attempt for this task (candidate view
    /// only; lets a reload with both attempts used still submit). Omitted while there is none.</summary>
    [JsonPropertyName("lastStoragePath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastStoragePath { get; set; }
    /// <summary>1-based position of the task in the candidate's full route (candidate view only), so
    /// "Response 3 of 8" survives a reload that omits the tasks already submitted.</summary>
    [JsonPropertyName("responseNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ResponseNumber { get; set; }
    [JsonPropertyName("responseTotal")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ResponseTotal { get; set; }

    public PlacementSpeakingTask CloneForCandidate()
    {
        var copy = (PlacementSpeakingTask)MemberwiseClone();
        copy.TraitsScored = new List<string>(TraitsScored);
        copy.AudioScript = null;
        copy.InterlocutorLine = null;
        copy.Form = null;
        return copy;
    }

    /// <summary>The set this task belongs to: "A" when the seed names none.</summary>
    [JsonIgnore]
    public string FormOrDefault => string.IsNullOrWhiteSpace(Form) ? PlacementForms.Default : Form!;
}

public sealed class PlacementWordGuidance
{
    [JsonPropertyName("min")] public int Min { get; set; }
    [JsonPropertyName("max")] public int Max { get; set; }
}

public sealed class PlacementWritingTask
{
    [JsonPropertyName("task_id")] public string TaskId { get; set; } = string.Empty;
    [JsonPropertyName("route")] public string Route { get; set; } = string.Empty;
    [JsonPropertyName("task_type")] public string TaskType { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("prompt")] public string Prompt { get; set; } = string.Empty;
    [JsonPropertyName("target")] public string? Target { get; set; }
    [JsonPropertyName("focus")] public string? Focus { get; set; }
    [JsonPropertyName("word_guidance")] public PlacementWordGuidance? WordGuidance { get; set; }
    [JsonPropertyName("weight")] public double Weight { get; set; }
    [JsonPropertyName("scored_in_writing_level")] public bool ScoredInWritingLevel { get; set; }
    [JsonPropertyName("topic_family")] public string? TopicFamily { get; set; }
    [JsonPropertyName("timeLimitSeconds")] public int TimeLimitSeconds { get; set; } = 300;
    /// <summary>Which complete set of the route's tasks this one belongs to. The pilot bank is one set
    /// (null reads as "A"); an alternate set ("B", ...) lets a retest see different tasks. A session
    /// is served ONE set, so the task types, weights and evidence rules are unchanged. Never sent to
    /// the candidate.</summary>
    [JsonPropertyName("form")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Form { get; set; }
    /// <summary>The content pack this task came from; null for the pilot bank.</summary>
    [JsonIgnore] public string? PackId { get; set; }
    [JsonPropertyName("audio_script")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AudioScript { get; set; }
    [JsonPropertyName("audio")] public PlacementTaskAudio? Audio { get; set; }
    // Candidate view only (all omitted while null): the server-anchored clock and the saved draft.
    /// <summary>When the candidate started this task (server clock), once they have.</summary>
    [JsonPropertyName("startedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StartedAt { get; set; }
    /// <summary>The server deadline (startedAt + the time limit incl. any approved extra time).</summary>
    [JsonPropertyName("deadlineAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeadlineAt { get; set; }
    /// <summary>The server's clock when this response was built (lets the browser correct its offset).</summary>
    [JsonPropertyName("serverNow")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ServerNow { get; set; }
    /// <summary>The last text the server autosaved for this task.</summary>
    [JsonPropertyName("draft")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Draft { get; set; }

    public PlacementWritingTask CloneForCandidate()
    {
        var copy = (PlacementWritingTask)MemberwiseClone();
        copy.AudioScript = null;
        copy.Form = null;
        return copy;
    }

    /// <summary>The set this task belongs to: "A" when the seed names none.</summary>
    [JsonIgnore]
    public string FormOrDefault => string.IsNullOrWhiteSpace(Form) ? PlacementForms.Default : Form!;
}

public sealed class PlacementRestrictedKey
{
    public string ItemId { get; set; } = string.Empty;
    public string Module { get; set; } = string.Empty;
    public string Band { get; set; } = string.Empty;
    public string KeyOptionId { get; set; } = string.Empty;
    public string AuthoringLetter { get; set; } = string.Empty;
    public string AnswerText { get; set; } = string.Empty;
    public int OptionCount { get; set; }
    public string? EvidenceFocus { get; set; }
    public string? Rationale { get; set; }
}

/// <summary>One produced audio asset (stimulus or Speaking prompt).</summary>
public sealed class PlacementMediaAsset
{
    [JsonPropertyName("opus_path")] public string OpusPath { get; set; } = string.Empty;
    [JsonPropertyName("mp3_path")] public string Mp3Path { get; set; } = string.Empty;
    [JsonPropertyName("duration_sec")] public double DurationSec { get; set; }
}

public static class PlacementLimits
{
    /// <summary>Brief P0: at most two recording attempts per Speaking task; the
    /// final submitted attempt is the one scored.</summary>
    public const int SpeakingMaxAttempts = 2;

    /// <summary>The server accepts a submission up to 3 s past the deadline.</summary>
    public const long GraceWindowMs = 3000;

    // Admin-panel tunables (owner directive 2026-10-23), read at each check.
    public static int MaxRecordingBytes => OetLearner.Api.Services.TunableConfig.Tunables.PlacementMaxRecordingMb.Value * 1024 * 1024;

    public static int MaxInlineAudioBytes => OetLearner.Api.Services.TunableConfig.Tunables.PlacementMaxInlineAudioMb.Value * 1024 * 1024;

    public const int RetentionDays = 90;

    public static readonly string[] TechnicalReasons =
    {
        "audio_unavailable", "audio_decode_error", "audio_zero_duration", "media_timeout",
    };

    public const int MaxTechnicalReportsPerModule = 3;

    public const string TechnicalFlag = "technical_media_failure";

    public const string ExtraTimeIgnoredFlag = "extra_time_request_ignored";

    /// <summary>The note a Speaking/Writing skill carries when a submitted response had nothing to assess (a blank, silent,
    /// non-English or corrupt capture). Plain wording, no reference to any reviewer: the result is final and the candidate can
    /// take the test again.</summary>
    public const string NotAssessableNote = "This part could not be assessed because the response was blank, silent or unreadable. You can take this skill's test again at any time.";

    /// <summary>The note a Speaking/Writing skill carries when the assessment ended in a technical problem on our side that the
    /// candidate can retry at no cost.</summary>
    public const string TechnicalNote = "This part could not be assessed because of a technical problem on our side. Your answer is saved: select Retry assessment to try again at no cost.";

    /// <summary>The note a Speaking/Writing skill carries while its automated
    /// assessment is still running.</summary>
    public const string AssessingNote = "Being assessed - your result appears here in a moment.";

    /// <summary>The note the retired review step wrote into reports stored before 2 Dec 2026. It is never written any more; a
    /// stored report that still carries it is shown to the candidate as <see cref="NotAssessableNote"/>.</summary>
    public const string LegacyQueuedNote = "Queued for human review - not yet scored.";

    /// <summary>True for the candidate note a skill carries when it has no committed result (still being assessed, a technical
    /// outcome the candidate can retry, or a response that could not be assessed).</summary>
    public static bool IsNoResultNote(string? text) =>
        string.Equals(text, AssessingNote, StringComparison.Ordinal)
        || string.Equals(text, LegacyQueuedNote, StringComparison.Ordinal)
        || string.Equals(text, TechnicalNote, StringComparison.Ordinal)
        || string.Equals(text, NotAssessableNote, StringComparison.Ordinal);

    public const string SpeakingRepeatInstruction = "Listen to the sentence, then repeat it exactly as you hear it.";

    public const string SpeakingRetellInstruction = "Listen to the recording, then summarise what you heard.";

    /// <summary>Exam goals a candidate may choose (brief section 2). Guidance only:
    /// the goal never changes difficulty, routing or scoring.</summary>
    public static readonly string[] Goals = { "General English", "IELTS", "TOEFL", "PTE", "OET" };

    public const string DefaultGoal = "General English";

    public const int MaxGoalDetailLength = 80;
}

// ── Candidate delivery ───────────────────────────────────────────────────────

public sealed class PlacementItemPayload
{
    [JsonPropertyName("item_id")] public string ItemId { get; set; } = string.Empty;
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("stem")] public string Stem { get; set; } = string.Empty;
    [JsonPropertyName("options")] public List<PlacementOption> Options { get; set; } = new();
}

/// <summary>The unit handed to the candidate (also stored on the module state as
/// the current unit). Wire shape is fixed: lib/api/placement.ts reads it.</summary>
public sealed class PlacementDeliveryUnit
{
    [JsonPropertyName("stimulus_id")] public string? StimulusId { get; set; }
    [JsonPropertyName("stimulus_text")] public string? StimulusText { get; set; }
    [JsonPropertyName("stimulus_type")] public string? StimulusType { get; set; }
    [JsonPropertyName("audio_url")] public string? AudioUrl { get; set; }
    [JsonPropertyName("items")] public List<PlacementItemPayload> Items { get; set; } = new();
    [JsonPropertyName("deadline_at")] public string DeadlineAt { get; set; } = string.Empty;
    [JsonPropertyName("module_complete")] public bool ModuleComplete { get; set; }
    [JsonPropertyName("time_budget_sec")] public double TimeBudgetSec { get; set; }
    [JsonPropertyName("started_at")] public string? StartedAt { get; set; }
    [JsonPropertyName("audio_duration_sec")] public double? AudioDurationSec { get; set; }
    [JsonPropertyName("max_plays")] public int? MaxPlays { get; set; }
    /// <summary>How many times this unit's audio has already been started. Persisted on the current unit so a
    /// reload cannot hand the candidate a fresh replay allowance.</summary>
    [JsonPropertyName("plays_used")] public int PlaysUsed { get; set; }
    /// <summary>Number of the unit's first question inside its part (answered items + 1), stamped when the unit is
    /// delivered so the numbering the candidate sees survives a reload. Null on units stored before it existed.</summary>
    [JsonPropertyName("first_number")] public int? FirstNumber { get; set; }
    /// <summary>How many times the unit's clock was restarted because the candidate came back after the deadline
    /// had passed (a closed page, a lost connection). One restart is allowed; a second expiry is an ordinary
    /// late answer. Never shown to the candidate.</summary>
    [JsonPropertyName("recovered")] public int Recovered { get; set; }

    public PlacementDeliveryUnit Clone()
    {
        var copy = (PlacementDeliveryUnit)MemberwiseClone();
        copy.Items = Items.Select(i => new PlacementItemPayload
        {
            ItemId = i.ItemId,
            Module = i.Module,
            Stem = i.Stem,
            Options = i.Options.Select(o => new PlacementOption { OptionId = o.OptionId, Text = o.Text }).ToList(),
        }).ToList();
        return copy;
    }
}

// ── Routing / confirmation state ─────────────────────────────────────────────

public sealed class PlacementLocatorEvent
{
    [JsonPropertyName("band")] public string Band { get; set; } = string.Empty;
    [JsonPropertyName("item_ids")] public List<string> ItemIds { get; set; } = new();
    [JsonPropertyName("correct")] public int Correct { get; set; }
    /// <summary>"pair" or "tie".</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "pair";
}

public sealed class PlacementLocatorState
{
    [JsonPropertyName("band")] public string Band { get; set; } = PlacementBands.B1;
    /// <summary>"none" | "up" | "down".</summary>
    [JsonPropertyName("direction")] public string Direction { get; set; } = "none";
    [JsonPropertyName("used")] public int Used { get; set; }
    [JsonPropertyName("pair_results")] public Dictionary<string, int> PairResults { get; set; } = new();
    [JsonPropertyName("trace")] public List<PlacementLocatorEvent> Trace { get; set; } = new();
    [JsonPropertyName("waiting_tie")] public bool WaitingTie { get; set; }
}

public sealed class PlacementConfirmationOutcome
{
    [JsonPropertyName("band")] public string? Band { get; set; }
    /// <summary>Two entries (lower, upper) or null.</summary>
    [JsonPropertyName("range")] public string[]? Range { get; set; }
    [JsonPropertyName("notes")] public List<string> Notes { get; set; } = new();
    [JsonPropertyName("flags")] public List<string> Flags { get; set; } = new();
    [JsonPropertyName("evidence_shortfall")] public bool EvidenceShortfall { get; set; }
    /// <summary>"Low" or null.</summary>
    [JsonPropertyName("confidence_cap")] public string? ConfidenceCap { get; set; }
}

public sealed class PlacementBlockEvidence
{
    public PlacementBlockEvidence(int correct, int size)
    {
        Correct = correct;
        Size = size;
    }

    public int Correct { get; }
    public int Size { get; }

    public double Proportion => Size == 0 ? 0.0 : (double)Correct / Size;
    public bool IsStrong => Proportion >= 0.8;
    public bool IsWeak => Proportion <= 0.4;
    public bool IsBorderline => !IsStrong && !IsWeak;
}

public sealed class PlacementTechnicalExclusion
{
    [JsonPropertyName("item_ids")] public List<string> ItemIds { get; set; } = new();
    [JsonPropertyName("stimulus_id")] public string? StimulusId { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = string.Empty;
    [JsonPropertyName("reported_at")] public string ReportedAt { get; set; } = string.Empty;
}

public sealed class PlacementObjectiveResponse
{
    [JsonPropertyName("response_id")] public string ResponseId { get; set; } = string.Empty;
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = string.Empty;
    [JsonPropertyName("item_id")] public string ItemId { get; set; } = string.Empty;
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("band")] public string Band { get; set; } = string.Empty;
    [JsonPropertyName("permutation")] public List<string> Permutation { get; set; } = new();
    [JsonPropertyName("selected_option_id")] public string? SelectedOptionId { get; set; }
    [JsonPropertyName("omitted")] public bool Omitted { get; set; }
    [JsonPropertyName("correct")] public bool Correct { get; set; }
    [JsonPropertyName("response_ms")] public long ResponseMs { get; set; }
    [JsonPropertyName("replay_count")] public int ReplayCount { get; set; }
    [JsonPropertyName("submitted_at")] public string SubmittedAt { get; set; } = string.Empty;
    [JsonPropertyName("purpose")] public string Purpose { get; set; } = string.Empty;
    /// <summary>True when the candidate's browser submitted this answer because the timer ran out
    /// (telemetry only; the server's own deadline decides lateness).</summary>
    [JsonPropertyName("timed_out")] public bool TimedOut { get; set; }
}

/// <summary>Per-module routing + confirmation state for Language Systems,
/// Reading and Listening (mirrors the engine's RuntimeObjectiveState).</summary>
public sealed class PlacementObjectiveState
{
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    /// <summary>"pending" | "in_progress" | "complete".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("locator")] public PlacementLocatorState Locator { get; set; } = new();
    [JsonPropertyName("bracket")] public string[]? Bracket { get; set; }
    /// <summary>"none" | "lower" | "upper" | "boundary" | "extension" | "descent" | "aberrant_recheck" | "complete".</summary>
    [JsonPropertyName("confirmation_stage")] public string ConfirmationStage { get; set; } = "none";
    [JsonPropertyName("lower_correct")] public int LowerCorrect { get; set; }
    [JsonPropertyName("lower_total")] public int LowerTotal { get; set; }
    [JsonPropertyName("upper_correct")] public int UpperCorrect { get; set; }
    [JsonPropertyName("upper_total")] public int UpperTotal { get; set; }
    [JsonPropertyName("used_item_ids")] public HashSet<string> UsedItemIds { get; set; } = new();
    [JsonPropertyName("current_delivery_unit")] public PlacementDeliveryUnit? CurrentDeliveryUnit { get; set; }
    [JsonPropertyName("outcome")] public PlacementConfirmationOutcome? Outcome { get; set; }
    [JsonPropertyName("responses")] public List<PlacementObjectiveResponse> Responses { get; set; } = new();
    [JsonPropertyName("current_pair_scores")] public List<bool> CurrentPairScores { get; set; } = new();
    [JsonPropertyName("confirm_remaining")] public int ConfirmRemaining { get; set; }
    [JsonPropertyName("confirm_shortfall")] public bool ConfirmShortfall { get; set; }
    [JsonPropertyName("boundary_correct")] public int BoundaryCorrect { get; set; }
    [JsonPropertyName("boundary_total")] public int BoundaryTotal { get; set; }
    [JsonPropertyName("extension_correct")] public int ExtensionCorrect { get; set; }
    [JsonPropertyName("extension_total")] public int ExtensionTotal { get; set; }
    [JsonPropertyName("descent_correct")] public int DescentCorrect { get; set; }
    [JsonPropertyName("descent_total")] public int DescentTotal { get; set; }
    [JsonPropertyName("recheck_correct")] public int RecheckCorrect { get; set; }
    [JsonPropertyName("recheck_total")] public int RecheckTotal { get; set; }
    [JsonPropertyName("enemy_conflicts")] public List<string> EnemyConflicts { get; set; } = new();
    [JsonPropertyName("technical_exclusions")] public List<PlacementTechnicalExclusion> TechnicalExclusions { get; set; } = new();
    /// <summary>When the first unit of this part was delivered / when the part ended (telemetry).</summary>
    [JsonPropertyName("started_at")] public string? StartedAt { get; set; }
    [JsonPropertyName("completed_at")] public string? CompletedAt { get; set; }

    public static PlacementObjectiveState Create(string module) => new() { Module = module };

    /// <summary>True while a §4.2 confirmation block is being delivered.</summary>
    [JsonIgnore]
    public bool ConfirmationActive =>
        ConfirmationStage is "lower" or "upper" or "boundary" or "extension" or "descent" or "aberrant_recheck";
}

// ── Productive modules ───────────────────────────────────────────────────────

public sealed class PlacementProductiveRating
{
    [JsonPropertyName("rating_id")] public string RatingId { get; set; } = string.Empty;
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = string.Empty;
    [JsonPropertyName("task_id")] public string TaskId { get; set; } = string.Empty;
    /// <summary>"SPK" | "WRT".</summary>
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("route")] public string Route { get; set; } = PlacementRoutes.B1B2;
    /// <summary>"ai" | "system" (an honest "could not be assessed" outcome) | "human" (an old staff score, kept as it was stored).
    /// A stored "pending_review" is the retired review placeholder and is replaced by an automatic re-assessment.</summary>
    [JsonPropertyName("rater")] public string Rater { get; set; } = "ai";
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("prompt_version")] public string PromptVersion { get; set; } = string.Empty;
    /// <summary>The rubric the traits were scored under. A rating stored without this member
    /// was scored under the five-trait rubric, so the default is the legacy version.</summary>
    [JsonPropertyName("rubric_version")] public string RubricVersion { get; set; } = PlacementMethod.LegacyVersion;
    [JsonPropertyName("benchmark_set")] public string? BenchmarkSet { get; set; }
    [JsonPropertyName("usable")] public bool Usable { get; set; }
    [JsonPropertyName("unusable_reason")] public string? UnusableReason { get; set; }
    [JsonPropertyName("at_lower")] public Dictionary<string, int> AtLower { get; set; } = new();
    [JsonPropertyName("at_upper")] public Dictionary<string, int> AtUpper { get; set; } = new();
    [JsonPropertyName("transcript")] public string? Transcript { get; set; }
    [JsonPropertyName("rationale")] public string Rationale { get; set; } = string.Empty;
    [JsonPropertyName("flags")] public List<string> Flags { get; set; } = new();
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = string.Empty;
    [JsonPropertyName("superseded_by")] public string? SupersededBy { get; set; }
    [JsonPropertyName("regeneration_reason")] public string? RegenerationReason { get; set; }
    /// <summary>Always "none" for a new rating. A stored "queued" belongs to the retired review step and is replaced by an
    /// automatic re-assessment; "reviewed" marks an old staff score.</summary>
    [JsonPropertyName("human_review_status")] public string HumanReviewStatus { get; set; } = "none";
    /// <summary>The staff member who recorded a human score or ran a rescore (platform user id);
    /// null for automated ratings.</summary>
    [JsonPropertyName("reviewer_id")] public string? ReviewerId { get; set; }
    [JsonPropertyName("reviewer_name")] public string? ReviewerName { get; set; }

    /// <summary>Runtime only, never stored: the automated rating could not be made because the provider was
    /// temporarily unavailable (the gateway busy, unreachable, a failed call ...). The rating pipeline keeps the
    /// task waiting and retries it on a schedule instead of storing this placeholder for a person.</summary>
    [JsonIgnore] public bool RetryableFailure { get; set; }

    /// <summary>Runtime only, never stored: the short sentence that says why the provider call failed (no response body, no
    /// credential). It rides into the task's attempt log so the admin panel can show what each retry hit.</summary>
    [JsonIgnore] public string? FailureDetail { get; set; }

    public PlacementProductiveRating Clone()
    {
        var copy = (PlacementProductiveRating)MemberwiseClone();
        copy.AtLower = new Dictionary<string, int>(AtLower);
        copy.AtUpper = new Dictionary<string, int>(AtUpper);
        copy.Flags = new List<string>(Flags);
        return copy;
    }
}

/// <summary>One stored recording attempt for a Speaking task.</summary>
public sealed class PlacementSpeakingUpload
{
    [JsonPropertyName("storage_path")] public string StoragePath { get; set; } = string.Empty;
    [JsonPropertyName("attempt")] public int Attempt { get; set; }
    [JsonPropertyName("uploaded_at")] public string UploadedAt { get; set; } = string.Empty;
    [JsonPropertyName("duration_sec")] public double? DurationSec { get; set; }
    [JsonPropertyName("clipping_ratio")] public double? ClippingRatio { get; set; }
    [JsonPropertyName("speech_ratio")] public double? SpeechRatio { get; set; }
    [JsonPropertyName("container")] public string Container { get; set; } = "unknown";
    [JsonPropertyName("metrics_provenance")] public string MetricsProvenance { get; set; } = "unparsed";
    [JsonPropertyName("size_bytes")] public long SizeBytes { get; set; }
}

/// <summary>Per-task facts kept for reviewers, latency reporting and the telemetry the
/// closure specification requires. None of it changes a score.</summary>
public sealed class PlacementTaskMeta
{
    /// <summary>When the candidate started the task (Writing: the server-anchored clock start).</summary>
    [JsonPropertyName("started_at")] public string? StartedAt { get; set; }
    /// <summary>Writing: the server deadline (started_at + the task's time limit incl. extra time).</summary>
    [JsonPropertyName("deadline_at")] public string? DeadlineAt { get; set; }
    /// <summary>When the submission was stored; the start of the assessment-latency clock.</summary>
    [JsonPropertyName("submitted_at")] public string? SubmittedAt { get; set; }
    /// <summary>The browser submitted because the timer ran out.</summary>
    [JsonPropertyName("auto_submitted")] public bool AutoSubmitted { get; set; }
    /// <summary>Milliseconds the submission arrived after the server deadline (0 when on time).</summary>
    [JsonPropertyName("late_ms")] public long LateMs { get; set; }
    /// <summary>Failed server autosaves the browser counted for this Writing task.</summary>
    [JsonPropertyName("autosave_errors")] public int AutosaveErrors { get; set; }
    /// <summary>Failed recording uploads the browser counted for this Speaking task.</summary>
    [JsonPropertyName("upload_failures")] public int UploadFailures { get; set; }
    /// <summary>Writing: words in the submitted text (counted on the server).</summary>
    [JsonPropertyName("word_count")] public int WordCount { get; set; }

    // ── Automated-rating retry state (owner order 2026-10-21) ──
    // A temporary provider error never sends a response to a person: the task keeps waiting here and the
    // rating sweep retries it every 15 minutes until it is rated (or a day has passed). None of it changes a score.

    /// <summary>How many automated attempts ended in a temporary provider error.</summary>
    [JsonPropertyName("rating_attempts")] public int RatingAttempts { get; set; }
    /// <summary>The short code of the last temporary error (for example opencode_overloaded).</summary>
    [JsonPropertyName("last_rating_error")] public string? LastRatingError { get; set; }
    [JsonPropertyName("last_rating_error_at")] public string? LastRatingErrorAt { get; set; }
    /// <summary>When the sweep may start the next automated attempt; null when the task is not waiting for a retry.
    /// Also the claim marker: the sweep pushes it forward before it starts an attempt, so two API processes
    /// never start the same attempt.</summary>
    [JsonPropertyName("next_rating_attempt_at")] public string? NextRatingAttemptAt { get; set; }

    /// <summary>Every automatic attempt that ended in a temporary provider error, oldest first, capped at the last 100. The admin
    /// panel shows it per task so the whole retry loop is traceable. It never changes a score.</summary>
    [JsonPropertyName("rating_attempt_log")] public List<PlacementRatingAttemptLogEntry>? RatingAttemptLog { get; set; }

    /// <summary>When the retry window of this task started: the submission time, or the moment the candidate asked for a free retry.</summary>
    [JsonPropertyName("retry_window_start_at")] public string? RetryWindowStartAt { get; set; }
    /// <summary>True when the retry window ended with the task still unrated (a technical outcome on our side): the sweep stops
    /// retrying it, nothing is stored as a result, and the candidate may restart it with one button at no cost.</summary>
    [JsonPropertyName("rating_exhausted")] public bool RatingExhausted { get; set; }
    /// <summary>The failed-attempt count when the candidate last asked for a free retry, so the fast 15-minute cadence starts afresh
    /// without reusing an earlier operation id (<see cref="RatingAttempts"/> keeps counting).</summary>
    [JsonPropertyName("retry_attempt_base")] public int RetryAttemptBase { get; set; }

    // ── Saved intermediate output (owner brief 2 Dec 2026, B01/B02) ──
    // The Speaking listener's report is saved as soon as it exists, so an automatic retry of the rating step reuses it and the
    // recording is never listened to (and paid for) twice. Keyed to the recording by its hash, so a different recording never
    // reuses it.

    /// <summary>The listener model's own JSON report of the recording; never shown to anyone.</summary>
    [JsonPropertyName("listening_report")] public string? ListeningReport { get; set; }
    [JsonPropertyName("listening_audio_hash")] public string? ListeningAudioHash { get; set; }
}

/// <summary>One failed automatic rating attempt of a task.</summary>
public sealed class PlacementRatingAttemptLogEntry
{
    [JsonPropertyName("at")] public string At { get; set; } = string.Empty;
    [JsonPropertyName("reason")] public string Reason { get; set; } = string.Empty;
    [JsonPropertyName("detail")] public string? Detail { get; set; }
}

public sealed class PlacementProductiveState
{
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("route")] public string? Route { get; set; }
    [JsonPropertyName("task_ids")] public List<string> TaskIds { get; set; } = new();
    [JsonPropertyName("drafts")] public Dictionary<string, string> Drafts { get; set; } = new();
    [JsonPropertyName("submitted_tasks")] public HashSet<string> SubmittedTasks { get; set; } = new();
    [JsonPropertyName("ratings")] public List<PlacementProductiveRating> Ratings { get; set; } = new();
    /// <summary>task_id → storage path of the recording that was submitted and scored.</summary>
    [JsonPropertyName("audio_paths")] public Dictionary<string, string> AudioPaths { get; set; } = new();
    /// <summary>task_id → every recording attempt made (max <see cref="PlacementLimits.SpeakingMaxAttempts"/>).</summary>
    [JsonPropertyName("uploads")] public Dictionary<string, List<PlacementSpeakingUpload>> Uploads { get; set; } = new();
    /// <summary>task_id → attempts used (mirrors uploads count; reported to the review console).</summary>
    [JsonPropertyName("attempts")] public Dictionary<string, int> Attempts { get; set; } = new();
    /// <summary>task_id → per-task facts (start, submit time, auto-submit, lateness, counts).</summary>
    [JsonPropertyName("task_meta")] public Dictionary<string, PlacementTaskMeta> TaskMeta { get; set; } = new();
    /// <summary>When the part was first opened / when its last task was submitted.</summary>
    [JsonPropertyName("started_at")] public string? StartedAt { get; set; }
    [JsonPropertyName("completed_at")] public string? CompletedAt { get; set; }
    /// <summary>The task set ("A", "B", ...) this attempt was served; chosen once, so a reload or another
    /// device always gets the same tasks. Null until the part is first opened (and on attempts that
    /// predate task sets, which were all set "A").</summary>
    [JsonPropertyName("form")] public string? Form { get; set; }

    public static PlacementProductiveState Create(string module) => new() { Module = module };
}

// ── Accommodations ───────────────────────────────────────────────────────────

public sealed class PlacementExtraTimeApproval
{
    [JsonPropertyName("approval_id")] public string ApprovalId { get; set; } = string.Empty;
    [JsonPropertyName("approved_by")] public string ApprovedBy { get; set; } = string.Empty;
    [JsonPropertyName("approved_by_name")] public string? ApprovedByName { get; set; }
    [JsonPropertyName("approved_at")] public string ApprovedAt { get; set; } = string.Empty;
}

public sealed class PlacementAccommodations
{
    public const int MaxExtraTimePercent = 100;
    public const int LegacyExtendedTimePercent = 50;

    [JsonPropertyName("extended_time")] public bool ExtendedTime { get; set; }
    [JsonPropertyName("extra_time_percent")] public int ExtraTimePercent { get; set; }
    [JsonPropertyName("extra_time_approval")] public PlacementExtraTimeApproval? ExtraTimeApproval { get; set; }
    [JsonPropertyName("transcript_access")] public bool TranscriptAccess { get; set; }
    [JsonPropertyName("oral_reading_alternative")] public bool OralReadingAlternative { get; set; }
    [JsonPropertyName("high_contrast")] public bool HighContrast { get; set; }
    [JsonPropertyName("text_scale")] public double TextScale { get; set; } = 1.0;
    [JsonPropertyName("spacing")] public string Spacing { get; set; } = "normal";
    [JsonPropertyName("keyboard_only")] public bool KeyboardOnly { get; set; }

    public int EffectiveExtraTimePercent()
    {
        if (ExtraTimePercent == 0 && ExtendedTime) return LegacyExtendedTimePercent;
        return Math.Min(Math.Max(ExtraTimePercent, 0), MaxExtraTimePercent);
    }
}

// ── Session ──────────────────────────────────────────────────────────────────

public sealed class PlacementSessionState
{
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = string.Empty;
    [JsonPropertyName("candidate_uid")] public string CandidateUid { get; set; } = string.Empty;
    [JsonPropertyName("mode")] public string Mode { get; set; } = "free_beta";
    /// <summary>Which test the attempt is: the complete test (the default, and what every attempt stored before
    /// stand-alone tests existed was) or one of the four stand-alone skill tests (<see cref="PlacementEntryModes"/>).</summary>
    [JsonPropertyName("entry_mode")] public string EntryMode { get; set; } = PlacementEntryModes.Complete;
    /// <summary>The candidate chose to finish a complete attempt with the parts they had done: what is done is
    /// reported, and every other skill is labelled as not assessed.</summary>
    [JsonPropertyName("finished_early")] public bool FinishedEarly { get; set; }
    /// <summary>When the attempt's last part (or the stand-alone skill) was submitted: the start of the service clock. Persisted
    /// once, so a refresh, an exit or a new sign-in never restarts the countdown (owner brief 2 Dec 2026, C01).</summary>
    [JsonPropertyName("assessment_submitted_at")] public string? AssessmentSubmittedAt { get; set; }
    /// <summary>The server deadline of the service target: the submission plus the target minutes in force at that moment.</summary>
    [JsonPropertyName("results_due_at")] public string? ResultsDueAt { get; set; }
    [JsonPropertyName("device_class")] public string DeviceClass { get; set; } = "desktop";
    [JsonPropertyName("state_version")] public long StateVersion { get; set; } = 1;
    [JsonPropertyName("last_response_time")] public string? LastResponseTime { get; set; }
    /// <summary>One of <see cref="PlacementLimits.Goals"/>. Guidance only.</summary>
    [JsonPropertyName("target_goal")] public string TargetGoal { get; set; } = PlacementLimits.DefaultGoal;
    /// <summary>Optional free-text target the candidate typed (for example "7.0 overall").
    /// Echoed in guidance; never converted to or from a CEFR level.</summary>
    [JsonPropertyName("target_detail")] public string? TargetDetail { get; set; }
    [JsonPropertyName("ui_language")] public string UiLanguage { get; set; } = "en";
    /// <summary>The assessment method the attempt started under (<see cref="PlacementMethod"/>).
    /// A session stored without it started under the five-trait method 2.0.0-beta.</summary>
    [JsonPropertyName("method_version")] public string MethodVersion { get; set; } = PlacementMethod.LegacyVersion;
    /// <summary>Counters from the browser's telemetry events (event type → count), capped and
    /// bounded; never candidate content.</summary>
    [JsonPropertyName("client_events")] public Dictionary<string, int> ClientEvents { get; set; } = new();
    [JsonPropertyName("accommodations")] public PlacementAccommodations Accommodations { get; set; } = new();
    [JsonPropertyName("flags")] public List<string> Flags { get; set; } = new();
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = string.Empty;
    [JsonPropertyName("ls_state")] public PlacementObjectiveState LsState { get; set; } = PlacementObjectiveState.Create(PlacementModules.LanguageSystems);
    [JsonPropertyName("rd_state")] public PlacementObjectiveState RdState { get; set; } = PlacementObjectiveState.Create(PlacementModules.Reading);
    [JsonPropertyName("lsn_state")] public PlacementObjectiveState LsnState { get; set; } = PlacementObjectiveState.Create(PlacementModules.Listening);
    [JsonPropertyName("spk_state")] public PlacementProductiveState SpkState { get; set; } = PlacementProductiveState.Create(PlacementModules.Speaking);
    [JsonPropertyName("wrt_state")] public PlacementProductiveState WrtState { get; set; } = PlacementProductiveState.Create(PlacementModules.Writing);
    [JsonPropertyName("productive_route")] public string? ProductiveRoute { get; set; }
    /// <summary>Item ids this candidate met in their recent earlier attempts. A retest prefers items that
    /// are NOT in this set (low overlap between forms); it is a preference only, so a thin band still
    /// delivers and never substitutes another band.</summary>
    [JsonPropertyName("prior_seen_item_ids")] public HashSet<string> PriorSeenItemIds { get; set; } = new();
    /// <summary>Speaking / Writing task ids met in recent earlier attempts (same preference for alternates).</summary>
    [JsonPropertyName("prior_seen_task_ids")] public HashSet<string> PriorSeenTaskIds { get; set; } = new();
    /// <summary>Content packs that were switched on when this attempt started; items from any other pack
    /// are never served to it. Null on attempts that predate packs, which therefore use the pilot bank
    /// alone and are not changed mid-way.</summary>
    [JsonPropertyName("active_pack_ids")] public List<string>? ActivePackIds { get; set; }
    [JsonPropertyName("result_report")] public PlacementResultReport? ResultReport { get; set; }
    [JsonPropertyName("previous_reports")] public List<PlacementResultReport> PreviousReports { get; set; } = new();

    /// <summary>True when an item or task that came from <paramref name="packId"/> may be served to this
    /// attempt. The pilot bank (no pack) always may.</summary>
    public bool AllowsPack(string? packId) =>
        packId == null || (ActivePackIds != null && ActivePackIds.Contains(packId));

    public PlacementObjectiveState? ObjectiveState(string module) => module switch
    {
        PlacementModules.LanguageSystems => LsState,
        PlacementModules.Reading => RdState,
        PlacementModules.Listening => LsnState,
        _ => null,
    };
}

// ── Result report ────────────────────────────────────────────────────────────

public sealed class PlacementSkillResult
{
    /// <summary>"RD" | "LSN" | "SPK" | "WRT" - Language Systems is never a skill.</summary>
    [JsonPropertyName("skill")] public string Skill { get; set; } = string.Empty;
    /// <summary>"measured" | "insufficient_evidence" | "not_measured" | "processing".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "not_measured";
    [JsonPropertyName("band")] public string? Band { get; set; }
    [JsonPropertyName("range")] public string[]? Range { get; set; }
    [JsonPropertyName("notes")] public List<string> Notes { get; set; } = new();
    [JsonPropertyName("canDo")] public List<string> CanDo { get; set; } = new();
    [JsonPropertyName("growthAreas")] public List<string> GrowthAreas { get; set; } = new();
}

public sealed class PlacementHeadline
{
    /// <summary>"indicative_overall" | "uneven" | "none".</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "none";
    [JsonPropertyName("band")] public string? Band { get; set; }
    [JsonPropertyName("range")] public string[]? Range { get; set; }
}

public sealed class PlacementLanguageSystemsDiagnostic
{
    [JsonPropertyName("band")] public string? Band { get; set; }
    [JsonPropertyName("range")] public string[]? Range { get; set; }
    [JsonPropertyName("constructsStrong")] public List<string> ConstructsStrong { get; set; } = new();
    [JsonPropertyName("constructsWeak")] public List<string> ConstructsWeak { get; set; } = new();
}

public sealed class PlacementLanguageSystemsArea
{
    [JsonPropertyName("correct")] public int Correct { get; set; }
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("strengths")] public List<string> Strengths { get; set; } = new();
    [JsonPropertyName("weaknesses")] public List<string> Weaknesses { get; set; } = new();
}

public sealed class PlacementLanguageSystemsBreakdown
{
    [JsonPropertyName("grammar")] public PlacementLanguageSystemsArea Grammar { get; set; } = new();
    [JsonPropertyName("vocabulary")] public PlacementLanguageSystemsArea Vocabulary { get; set; } = new();
}

public sealed class PlacementListenToWriteDiagnostic
{
    [JsonPropertyName("accuracy")] public string Accuracy { get; set; } = "unusable";
}

public sealed class PlacementDiagnosticsSummary
{
    [JsonPropertyName("languageSystems")] public PlacementLanguageSystemsDiagnostic LanguageSystems { get; set; } = new();
    /// <summary>Serialised as <c>diagnostics.language_systems</c> (platform contract).</summary>
    [JsonPropertyName("language_systems")] public PlacementLanguageSystemsBreakdown? LanguageSystemsBreakdown { get; set; }
    [JsonPropertyName("listenToWrite")] public PlacementListenToWriteDiagnostic? ListenToWrite { get; set; }
    [JsonPropertyName("pronunciationNotes")] public List<string> PronunciationNotes { get; set; } = new();
    [JsonPropertyName("fluencyNotes")] public List<string> FluencyNotes { get; set; } = new();
}

public sealed class PlacementReadinessLayer
{
    [JsonPropertyName("target")] public string Target { get; set; } = string.Empty;
    [JsonPropertyName("text")] public string Text { get; set; } = string.Empty;
    [JsonPropertyName("disclaimer")] public string Disclaimer { get; set; } = string.Empty;
    [JsonPropertyName("currencyNote")] public string? CurrencyNote { get; set; }
}

/// <summary>One sub-skill indicator (for example Reading → Inference): how many
/// answered items were correct. Never a band; shown as an indicator only.</summary>
public sealed class PlacementSubskillIndicator
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    /// <summary>Objective skills: answered items that were correct. Productive skills: 0.</summary>
    [JsonPropertyName("correct")] public int Correct { get; set; }
    /// <summary>Objective skills: answered items. Productive skills: rated tasks.</summary>
    [JsonPropertyName("total")] public int Total { get; set; }
    /// <summary>"items" (Reading, Listening) or "tasks" (Speaking, Writing).</summary>
    [JsonPropertyName("basis")] public string Basis { get; set; } = "items";
    /// <summary>"strength" | "developing" | "priority" | "not_enough_evidence".</summary>
    [JsonPropertyName("indicator")] public string Indicator { get; set; } = "not_enough_evidence";
}

public sealed class PlacementSubskillGroup
{
    /// <summary>"RD" | "LSN" | "SPK" | "WRT".</summary>
    [JsonPropertyName("skill")] public string Skill { get; set; } = string.Empty;
    [JsonPropertyName("items")] public List<PlacementSubskillIndicator> Items { get; set; } = new();
}

public sealed class PlacementActionStep
{
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("detail")] public string Detail { get; set; } = string.Empty;
    /// <summary>"RD" | "LSN" | "SPK" | "WRT" | "LS" | "ALL".</summary>
    [JsonPropertyName("skill")] public string Skill { get; set; } = "ALL";
}

public sealed class PlacementGoalGuidance
{
    [JsonPropertyName("goal")] public string Goal { get; set; } = PlacementLimits.DefaultGoal;
    [JsonPropertyName("detail")] public string? Detail { get; set; }
    [JsonPropertyName("steps")] public List<string> Steps { get; set; } = new();
    [JsonPropertyName("note")] public string Note { get; set; } = string.Empty;
}

public sealed class PlacementResultReport
{
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = string.Empty;
    /// <summary>"foundation_receptive" | "full".</summary>
    [JsonPropertyName("profileType")] public string ProfileType { get; set; } = "full";
    [JsonPropertyName("skills")] public List<PlacementSkillResult> Skills { get; set; } = new();
    [JsonPropertyName("diagnostics")] public PlacementDiagnosticsSummary Diagnostics { get; set; } = new();
    [JsonPropertyName("headline")] public PlacementHeadline Headline { get; set; } = new();
    /// <summary>"Low" | "Moderate" (never "High" before calibration).</summary>
    [JsonPropertyName("confidence")] public string Confidence { get; set; } = "Low";
    [JsonPropertyName("confidenceReasons")] public List<string> ConfidenceReasons { get; set; } = new();
    [JsonPropertyName("readiness")] public PlacementReadinessLayer? Readiness { get; set; }
    [JsonPropertyName("retestAdvice")] public string RetestAdvice { get; set; } = string.Empty;
    [JsonPropertyName("wordingVersion")] public string WordingVersion { get; set; } = "2.0.0-beta";
    [JsonPropertyName("generatedAt")] public string GeneratedAt { get; set; } = string.Empty;

    // Additive fields (closure brief 19 Oct 2026). Older stored reports lack them.
    [JsonPropertyName("rulesetVersion")] public string? RulesetVersion { get; set; }
    /// <summary>The assessment method (<see cref="PlacementMethod"/>) the result was produced
    /// under. Absent on reports stored before it existed, which used 2.0.0-beta.</summary>
    [JsonPropertyName("methodVersion")] public string? MethodVersion { get; set; }
    [JsonPropertyName("goal")] public PlacementGoalGuidance? Goal { get; set; }
    [JsonPropertyName("subskills")] public List<PlacementSubskillGroup> Subskills { get; set; } = new();
    [JsonPropertyName("strengths")] public List<string> Strengths { get; set; } = new();
    [JsonPropertyName("priorities")] public List<string> Priorities { get; set; } = new();
    [JsonPropertyName("actionPlan")] public List<PlacementActionStep> ActionPlan { get; set; } = new();
    /// <summary>True while any submitted Speaking/Writing task is still being assessed.</summary>
    [JsonPropertyName("processing")] public bool Processing { get; set; }
}

// ── Review queue ─────────────────────────────────────────────────────────────

public sealed class PlacementReviewFlag
{
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = string.Empty;
    [JsonPropertyName("task_id")] public string? TaskId { get; set; }
    [JsonPropertyName("flag_type")] public string FlagType { get; set; } = string.Empty;
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("details")] public string Details { get; set; } = string.Empty;
    [JsonPropertyName("timestamp")] public string Timestamp { get; set; } = string.Empty;
}

/// <summary>Typed failure of an engine operation; the facade maps it to the API
/// error the learner app already understands.</summary>
public sealed class PlacementEngineException : Exception
{
    public PlacementEngineException(string kind, string message)
        : base(message)
    {
        Kind = kind;
    }

    /// <summary>"invalid" | "not_found" | "conflict" | "forbidden" | "unavailable" | "limit".</summary>
    public string Kind { get; }

    public static PlacementEngineException Invalid(string message) => new("invalid", message);
    public static PlacementEngineException NotFound(string message) => new("not_found", message);
    public static PlacementEngineException Conflict(string message) => new("conflict", message);
    public static PlacementEngineException Forbidden(string message) => new("forbidden", message);
    public static PlacementEngineException Unavailable(string message) => new("unavailable", message);
    public static PlacementEngineException Limit(string message) => new("limit", message);
}

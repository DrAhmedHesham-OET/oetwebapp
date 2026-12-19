using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.Rulebook;

/// <summary>
/// Loads OET rulebook JSON content embedded in the assembly at build time.
/// The files live in /rulebooks at the repo root and are shared with the
/// TypeScript rule engine — both runtimes MUST see identical content.
/// </summary>
public interface IRulebookLoader
{
    OetRulebook Load(RuleKind kind, ExamProfession profession);
    IEnumerable<OetRulebook> All();
    OetRule? FindRule(RuleKind kind, ExamProfession profession, string ruleId);
    JsonElement GetAssessmentCriteria(RuleKind kind);
}

public sealed class RulebookLoader : IRulebookLoader
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private readonly Dictionary<string, OetRulebook> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<RuleKind, JsonElement> _assessmentCache = new();

    public RulebookLoader()
    {
        foreach (var kind in Enum.GetValues<RuleKind>())
        {
            foreach (var profession in Enum.GetValues<ExamProfession>())
            {
                var key = BuildKey(kind, profession);
                var stream = OpenResource($"OetRulebooks/{FolderOf(kind)}/{FolderOf(profession)}/rulebook.v1.json");
                if (stream is null) continue;
                using var _ = stream;
                var book = JsonSerializer.Deserialize<OetRulebook>(stream, JsonOpts);
                if (book is null) continue;
                _cache[key] = book;
            }
        }

        LoadExamModeBook(RuleKind.ReadingExamMode);
        LoadExamModeBook(RuleKind.ListeningExamMode);

        foreach (var kind in Enum.GetValues<RuleKind>())
        {
            var stream = OpenResource($"OetRulebooks/{FolderOf(kind)}/common/assessment-criteria.json");
            if (stream is null) continue;
            using var _ = stream;
            using var doc = JsonDocument.Parse(stream);
            _assessmentCache[kind] = doc.RootElement.Clone();
        }
    }

    /// <summary>
    /// Loads the candidate-facing exam-UX books, which do not follow the
    /// {kind}/{profession}/ layout the constructor loop assumes.
    ///
    /// <para>
    /// They live at <c>rulebooks/reading/_exam-mode/rulebook.v1.json</c> with no
    /// profession folder, because their own R01.6 / R01.10 make Reading and
    /// Listening profession-agnostic — the same exam runs for every candidate.
    /// The loop therefore looked for <c>reading/_exam-mode/{profession}/</c>,
    /// found nothing for all thirteen professions, and silently left both books
    /// unreachable through <see cref="All"/>. That is how 161 approved
    /// candidate-facing rules came to be present in the repository and absent
    /// from every consumer.
    /// </para>
    /// </summary>
    private void LoadExamModeBook(RuleKind kind)
    {
        using var stream = OpenResource($"OetRulebooks/{FolderOf(kind)}/rulebook.v1.json");
        if (stream is null) return;

        // The file states its own kind as the kebab-case "reading-exam-mode",
        // which RuleKind has no member for, and its profession as a "medicine"
        // sentinel. Both are rewritten on the parsed node before the record is
        // materialised, because OetRulebook pins a JsonStringEnumConverter on
        // Kind with a property attribute — and a property attribute beats
        // anything supplied through JsonSerializerOptions, so a tolerant
        // converter passed in options would simply be ignored and the whole
        // loader would throw on construction.
        //
        // The JSON itself is left alone: it ships verbatim to the TypeScript
        // engine, which reads these same files.
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(stream);
        }
        catch (JsonException)
        {
            return;
        }

        if (node is null) return;
        node["kind"] = kind.ToString();
        node["profession"] = ExamProfession.Medicine.ToString().ToLowerInvariant();

        var book = node.Deserialize<OetRulebook>(JsonOpts);
        if (book is null || book.Rules.Count == 0) return;

        // Keyed under Medicine so All() yields each book exactly once. Consumers
        // that care read Kind, not Profession, and the companion indexer strips
        // the profession precisely because these rules apply to everyone.
        _cache[BuildKey(kind, ExamProfession.Medicine)] = book;
    }

    public OetRulebook Load(RuleKind kind, ExamProfession profession)
    {
        var key = BuildKey(kind, profession);
        if (_cache.TryGetValue(key, out var book)) return book;
        // An allied-health profession without its own book for this kind uses
        // the "other allied health" book (e.g. Speaking has no Dietetics book),
        // so its learners are graded instead of failing with no result.
        if (IsAlliedHealth(profession)
            && _cache.TryGetValue(BuildKey(kind, ExamProfession.OtherAlliedHealth), out var allied))
        {
            return allied;
        }
        throw new RulebookNotFoundException(kind, profession);
    }

    public static bool IsAlliedHealth(ExamProfession profession)
        => profession is not (ExamProfession.Medicine or ExamProfession.Nursing
            or ExamProfession.Dentistry or ExamProfession.Pharmacy or ExamProfession.OtherAlliedHealth);

    public IEnumerable<OetRulebook> All() => _cache.Values;

    public OetRule? FindRule(RuleKind kind, ExamProfession profession, string ruleId)
    {
        if (!_cache.TryGetValue(BuildKey(kind, profession), out var book)) return null;
        return book.Rules.FirstOrDefault(r => string.Equals(r.Id, ruleId, StringComparison.OrdinalIgnoreCase));
    }

    public JsonElement GetAssessmentCriteria(RuleKind kind)
    {
        if (_assessmentCache.TryGetValue(kind, out var el)) return el;
        throw new InvalidOperationException($"Assessment criteria for {kind} not loaded.");
    }

    private static string BuildKey(RuleKind k, ExamProfession p) => $"{k}:{p}".ToLowerInvariant();

    private static string FolderOf(RuleKind kind) => kind switch
    {
        RuleKind.Writing => "writing",
        RuleKind.Speaking => "speaking",
        RuleKind.Grammar => "grammar",
        RuleKind.Pronunciation => "pronunciation",
        RuleKind.Vocabulary => "vocabulary",
        RuleKind.Conversation => "conversation",
        RuleKind.Listening => "listening",
        RuleKind.Reading => "reading",
        RuleKind.Remediation => "remediation",
        RuleKind.ListeningExamMode => "listening/_exam-mode",
        RuleKind.ReadingExamMode => "reading/_exam-mode",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static string FolderOf(ExamProfession p) => ToKebabCase(p.ToString());

    private static string ToKebabCase(string value)
    {
        var builder = new StringBuilder(value.Length + 4);
        for (var i = 0; i < value.Length; i++)
        {
            var current = value[i];
            if (i > 0 && char.IsUpper(current))
            {
                var previous = value[i - 1];
                var nextIsLower = i + 1 < value.Length && char.IsLower(value[i + 1]);
                if (char.IsLower(previous) || nextIsLower)
                {
                    builder.Append('-');
                }
            }

            builder.Append(char.ToLowerInvariant(current));
        }

        return builder.ToString();
    }

    private static Stream? OpenResource(string logicalName)
    {
        var asm = typeof(RulebookLoader).Assembly;
        var allNames = asm.GetManifestResourceNames();
        // LogicalName values were set with backslashes in the .csproj; embedded
        // resources preserve whichever separator was provided. Try both shapes
        // so the loader is robust to Windows and POSIX build hosts.
        string[] candidates =
        {
            logicalName,
            logicalName.Replace('/', '\\'),
            logicalName.Replace('\\', '/'),
            logicalName.Replace('/', '.'),
            logicalName.Replace('\\', '.'),
        };
        foreach (var candidate in candidates)
        {
            var match = allNames.FirstOrDefault(n => string.Equals(n, candidate, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return asm.GetManifestResourceStream(match);
        }
        return null;
    }
}

public sealed class RulebookNotFoundException(RuleKind kind, ExamProfession profession)
    : InvalidOperationException(
        $"OET rulebook not found for kind='{kind}' profession='{profession}'. " +
        "Only rulebooks with JSON files under /rulebooks/ are available.");

// Types — mirror lib/rulebook/types.ts

public enum RuleKind
{
    Writing,
    Speaking,
    Grammar,
    Pronunciation,
    Vocabulary,
    Conversation,
    Listening,
    Reading,
    Remediation,
    /// <summary>Listening candidate-facing exam-UX rules (rulebooks/listening/_exam-mode/).</summary>
    ListeningExamMode,
    /// <summary>Reading candidate-facing exam-UX rules (rulebooks/reading/_exam-mode/).</summary>
    ReadingExamMode,
}

public enum ExamProfession
{
    Medicine,
    Nursing,
    Dentistry,
    Pharmacy,
    Physiotherapy,
    Veterinary,
    Optometry,
    Radiography,
    OccupationalTherapy,
    SpeechPathology,
    Podiatry,
    Dietetics,
    OtherAlliedHealth,
}

public enum RuleSeverity { Critical, Major, Minor, Info }

/// <summary>
/// How a rule is enforced. CRITICAL rules without a `CheckId` must explicitly
/// declare an enforcement other than `Deterministic` so the CI gate can prove
/// the rule is not silently dropped.
/// </summary>
public enum RuleEnforcement
{
    /// <summary>A deterministic engine detector keyed by `CheckId` enforces this rule at lint time.</summary>
    Deterministic,
    /// <summary>The rule body is fed into the AI assessor prompt; the AI is the sole enforcer.</summary>
    AiGrounded,
    /// <summary>Only a human tutor can score this rule (e.g. acoustic tone).</summary>
    HumanReviewOnly,
}

public sealed record OetRulebookSection(string Id, string Title, int? Order = null);

public sealed record OetRulebook
{
    public string Version { get; init; } = "";
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RuleKind Kind { get; init; }
    [JsonConverter(typeof(LowercaseEnumConverter<ExamProfession>))]
    public ExamProfession Profession { get; init; }
    public string? PublishedAt { get; init; }
    public string? AuthoritySource { get; init; }
    public List<OetRulebookSection> Sections { get; init; } = new();
    public List<OetRule> Rules { get; init; } = new();
    public JsonElement? Tables { get; init; }
    public JsonElement? StateMachines { get; init; }
}

public sealed record OetRule
{
    public string Id { get; init; } = "";
    public string Section { get; init; } = "";
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";

    [JsonConverter(typeof(LowercaseEnumConverter<RuleSeverity>))]
    public RuleSeverity Severity { get; init; } = RuleSeverity.Info;

    public JsonElement? AppliesTo { get; init; } // string "all" or array of strings
    public string? TurnStage { get; init; }
    public List<string>? ExemplarPhrases { get; init; }
    public List<string>? ForbiddenPatterns { get; init; }
    public string? CheckId { get; init; }

    /// <summary>
    /// How the rule is enforced when there is no `CheckId`. The 2026-05-27
    /// rulebook compliance audit added this field so we can prove every
    /// critical/major rule is either deterministic, ai-grounded, or
    /// human-review-only.
    /// </summary>
    [JsonConverter(typeof(LowercaseEnumConverter<RuleEnforcement>))]
    public RuleEnforcement? Enforcement { get; init; }

    public JsonElement? Params { get; init; }
    public JsonElement? Examples { get; init; }
}

// Custom converter to accept lowercase enum values coming from JSON.
internal sealed class LowercaseEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var s = reader.GetString() ?? "";
        // Normalise to PascalCase to align with enum names (snake_case -> PascalCase).
        var parts = s.Split(new[] { '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
        var pascal = string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..].ToLowerInvariant()));
        if (Enum.TryParse<T>(pascal, ignoreCase: true, out var v)) return v;
        if (Enum.TryParse<T>(s, ignoreCase: true, out v)) return v;
        throw new JsonException($"Value '{s}' is not a valid {typeof(T).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString().ToLowerInvariant());
}

// Lint findings + inputs

public sealed record LintFinding(
    string RuleId,
    [property: JsonConverter(typeof(LowercaseEnumConverter<RuleSeverity>))]
    RuleSeverity Severity,
    string Message,
    string? Quote = null,
    int? Start = null,
    int? End = null,
    string? FixSuggestion = null);

public sealed record WritingLintInput(
    string LetterText,
    string LetterType,
    string? RecipientSpecialty = null,
    string? RecipientName = null,
    int? PatientAge = null,
    bool PatientIsMinor = false,
    WritingCaseNotesMarkers? CaseNotesMarkers = null,
    ExamProfession Profession = ExamProfession.Medicine,
    // Owner clarification (Writing Rule Enforcement Addendum Rev5, 10 Sep
    // 2026, §3 "Urgent closure"): the Model Answer generator/validator MAY
    // require the exact "at your earliest convenience" phrase and MAY
    // penalise repeating "urgent" outside the introduction; the CANDIDATE
    // grader must NOT. Default false (candidate/grader) since every existing
    // candidate-facing caller (coach, submission grading, lint endpoint)
    // omits this; only the Model Answer generation paths pass true.
    bool IsModelAnswer = false,
    // Owner Clarifications Addendum (14 Sep 2026) source-fidelity inputs.
    // When the canonical case notes are supplied, letter_date_unsupported
    // proves the letter date against the latest documented note date; when
    // the exact Writing Task is supplied, recipient_name_mismatch proves the
    // recipient's spelling ("Dr Malcom Still", as the task spells it). Both
    // detectors no-op when the corresponding text is absent, so every
    // existing caller keeps its behaviour.
    string? CaseNotesText = null,
    string? TaskText = null,
    // Senior Assessor Release Audit (16 Sep 2026, G6a): the scenario's
    // explicit today's date (WritingScenario.TodayDate). When supplied, a
    // Model Answer's letter date must equal it (letter_date_unsupported).
    // Candidate lanes never pass it.
    string? TodayDate = null,
    // Owner decision (19 Sep 2026): how much date the SOURCE actually gives. The date rules cannot
    // work this out inside the engine for a candidate, because the candidate lane never passes the
    // case notes or TodayDate in; the caller classifies it once (WritingRuleEngine.ClassifyDateAnchor)
    // and passes the answer. Unknown (the default) keeps every existing behaviour, so a caller that
    // does not know can never accidentally switch the date requirement off.
    LetterDateAnchor DateAnchor = LetterDateAnchor.Unknown,
    // Owner decision (22 Sep 2026): the source states two different ages for the patient with no DOB
    // to settle it (WritingScenarioSourceExceptions), so no Re: line age may be demanded.
    bool PatientAgeContradicted = false,
    // Owner direction (19 Dec 2026): the reader relationship read from the task and case notes. A candidate
    // assessment passes it so reader-aware detectors (for example the known-GP discharge-plan check) can see
    // that the reader already holds the patient's history and medicines. Null keeps every caller's old behaviour.
    WritingReaderProfile? ReaderProfile = null);

/// <summary>
/// What date evidence a scenario's source provides. Governs whether a letter date is required,
/// permitted or forbidden:
/// <list type="bullet">
/// <item><c>Unknown</c> — not classified; behave exactly as before (a date line is required).</item>
/// <item><c>Day</c> — a day-level date exists (todayDate or a dated note); existing rules apply.</item>
/// <item><c>MonthOnly</c> — the source names a month and year but no day. The letter date is
/// optional, and a Model Answer must not invent a day.</item>
/// <item><c>None</c> — the source gives no date at all. The letter date is optional, and a Model
/// Answer must omit it rather than invent one.</item>
/// </list>
/// A candidate is never penalised for omitting the date when the anchor is MonthOnly or None.
/// </summary>
public enum LetterDateAnchor
{
    Unknown = 0,
    Day = 1,
    MonthOnly = 2,
    None = 3,
}

public sealed record WritingCaseNotesMarkers(
    bool SmokingMentioned = false,
    bool DrinkingMentioned = false,
    bool AllergyMentioned = false,
    bool AtopicCondition = false,
    bool PatientInitiatedReferral = false,
    bool ConsentDocumented = false,
    string? FollowUpDate = null,
    bool ResultsEnclosed = false,
    // Ultimate Final §3.3: admission/discharge support for the
    // discharge-vs-simple-update classification. Derived from the canonical
    // case notes; discharge language in a letter is legitimate only when the
    // source documents the admission/discharge it depends on.
    bool AdmissionDocumented = false,
    bool DischargeDocumented = false);

public sealed record SpeakingTurn(
    string Speaker,    // "candidate" | "patient" | "interlocutor"
    string Text,
    int? StartMs = null,
    int? EndMs = null,
    string? Stage = null);

public sealed record SpeakingAuditInput(
    IReadOnlyList<SpeakingTurn> Transcript,
    string CardType,
    ExamProfession Profession = ExamProfession.Medicine,
    int? SilenceAfterDiagnosisMs = null);

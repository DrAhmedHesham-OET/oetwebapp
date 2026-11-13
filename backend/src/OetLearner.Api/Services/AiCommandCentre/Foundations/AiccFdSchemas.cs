using System.Text.Json;
using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

// Neutral, versioned Reading and Listening exam schemas (owner specification v2.1, sections 08 and 09; READ-BASE-02, LISTEN-BASE-02, spec line 1337).
// They describe SHAPE only: ids, structure, keys, evidence and audio metadata. They carry no blueprint, difficulty, style or wording rule, because the
// owner has not yet supplied or approved any (PENDING SOURCE). The generic validators in AiccFdValidators check only what is true of ANY exam of this shape.

public static class AiccFdConstants
{
    /// <summary>The asset type of the neutral round-trip fixture. An asset of this type can never be published.</summary>
    public const string FixtureAssetType = "neutral_fixture";

    public const string FixtureNotice = "NEUTRAL SCHEMA FIXTURE - not exam content";

    public const string ReadingSchemaVersion = "aicc.reading.exam/1";
    public const string ListeningSchemaVersion = "aicc.listening.exam/1";

    public const int ReadingPartA = 20;
    public const int ReadingPartB = 6;
    public const int ReadingPartC = 16;
    public const int ListeningPartA = 24;
    public const int ListeningPartB = 6;
    public const int ListeningPartC = 12;
    public const int TotalItems = 42;

    /// <summary>A media reference that points at nothing yet. The validator reports it as a warning, so a placeholder can never pass as real audio.</summary>
    public const string PlaceholderMediaPrefix = "placeholder://";

    public const string TypeChoice = "choice";
    public const string TypeText = "text";
}

public sealed record AiccFdSourceProvenance(string SuppliedBy, string? Origin, string? Note);

public sealed record AiccFdOption(string Id, string Text);

/// <summary>A span of a Reading text body: character offsets Start (inclusive) to End (exclusive). The quotation, when present, must equal the span.</summary>
public sealed record AiccFdEvidenceSpan(string TextId, int Start, int End, string? Quote);

public sealed record AiccFdReadingText(string TextId, string? Title, string Body, string? SourceRef);

public sealed record AiccFdReadingQuestion(
    string ItemId, int Number, string? TextId, string? SkillTag, string Type, string Stem, List<AiccFdOption>? Options, string Key,
    string? AlternativeKeyChallenge, string? Rationale, List<AiccFdEvidenceSpan>? Evidence, string? PredictedDifficulty, string? QuestionOnlyOutcome);

public sealed record AiccFdReadingPart(string PartId, string Code, string? Instructions, List<AiccFdReadingText> Texts, List<AiccFdReadingQuestion> Questions);

public sealed record AiccFdReadingExam(
    string SchemaVersion, string ExamId, string Title, string? FixtureNotice, AiccFdSourceProvenance? Provenance, string? BlueprintRef, List<AiccFdReadingPart> Parts);

public sealed record AiccFdSpeaker(string SpeakerId, string Role, string? VoicePresetId);

/// <summary>A voice preset. <c>VoiceId</c> is an opaque identifier (for example an ElevenLabs voice id); nothing here calls a voice provider.</summary>
public sealed record AiccFdVoicePreset(string PresetId, string VoiceId, string? Label, string? LicenceRef);

public sealed record AiccFdTurn(string TurnId, string SpeakerId, string Text);

public sealed record AiccFdAlignedWord(string Word, double StartSeconds, double EndSeconds);

/// <summary>One stretch of audio for one speaker turn. Times are seconds from the start of the whole recording.</summary>
public sealed record AiccFdAudioSegment(
    string SegmentId, string? PartId, string? TurnId, string SpeakerId, string? VoiceId, string AudioFileName, double StartSeconds, double EndSeconds,
    List<AiccFdAlignedWord>? Alignment);

/// <summary>An evidence span of a Listening turn: character offsets in the turn text, plus the audio timestamps the evidence maps to.</summary>
public sealed record AiccFdListeningEvidence(string TurnId, int Start, int End, string? Quote, double? StartSeconds, double? EndSeconds);

public sealed record AiccFdListeningItem(
    string ItemId, int Number, string? SkillTag, string Type, string Stem, List<AiccFdOption>? Options, string Key,
    string? AlternativeKeyChallenge, string? Rationale, List<AiccFdListeningEvidence>? Evidence, string? PredictedDifficulty, string? QuestionOnlyOutcome);

public sealed record AiccFdListeningPart(string PartId, string Code, string? Instructions, List<AiccFdTurn> Turns, List<AiccFdListeningItem> Items);

public sealed record AiccFdListeningExam(
    string SchemaVersion, string ExamId, string Title, string? FixtureNotice, AiccFdSourceProvenance? Provenance, string? BlueprintRef, double? TotalDurationSeconds,
    List<AiccFdSpeaker> Speakers, List<AiccFdVoicePreset> VoicePresets, List<AiccFdListeningPart> Parts, List<AiccFdAudioSegment> AudioSegments);

public sealed record AiccFdEvidenceTimestamp(string ItemId, string TurnId, double StartSeconds, double EndSeconds);

/// <summary>The audio side of a Listening exam on its own (LISTEN-BASE-02 and 05): speakers, voices, segments and the evidence timestamps.</summary>
public sealed record AiccFdAudioManifest(
    string ExamId, double? TotalDurationSeconds, List<AiccFdSpeaker> Speakers, List<AiccFdVoicePreset> VoicePresets, List<string> TurnIds,
    List<AiccFdAudioSegment> Segments, List<AiccFdEvidenceTimestamp> EvidenceTimestamps);

/// <summary>The one JSON dialect of the foundation schemas: camelCase, nulls omitted, so a document round-trips byte for byte.</summary>
public static class AiccFdJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>The typed document, or null when the JSON is not valid or does not have the shape.</summary>
    public static T? TryRead<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The audio side of an exam. Safe for a document with missing parts, turns, items or evidence (the JSON deserialiser leaves a missing list null,
    /// and the validators report the gap): nothing here throws on a null entry.</summary>
    public static AiccFdAudioManifest ManifestOf(AiccFdListeningExam exam)
    {
        var turnIds = new List<string>();
        var timestamps = new List<AiccFdEvidenceTimestamp>();
        foreach (var part in exam.Parts ?? new List<AiccFdListeningPart>())
        {
            if (part is null) continue;
            foreach (var turn in part.Turns ?? new List<AiccFdTurn>())
            {
                if (turn?.TurnId is { } turnId) turnIds.Add(turnId);
            }

            foreach (var item in part.Items ?? new List<AiccFdListeningItem>())
            {
                if (item is null) continue;
                foreach (var e in item.Evidence ?? new List<AiccFdListeningEvidence>())
                {
                    if (e is not null && e.StartSeconds is { } start && e.EndSeconds is { } end) timestamps.Add(new AiccFdEvidenceTimestamp(item.ItemId, e.TurnId, start, end));
                }
            }
        }

        return new AiccFdAudioManifest(exam.ExamId, exam.TotalDurationSeconds, exam.Speakers ?? new List<AiccFdSpeaker>(), exam.VoicePresets ?? new List<AiccFdVoicePreset>(),
            turnIds, exam.AudioSegments ?? new List<AiccFdAudioSegment>(), timestamps);
    }
}

/// <summary>The same shapes as JSON Schema documents, served so an importer, an exporter or a future factory can validate a file before it reaches the
/// server. Structure counts (20/6/16 and 24/6/12) are enforced by the validators, not by the schema, because they depend on the part codes.</summary>
public static class AiccFdJsonSchemas
{
    public const string ReadingExamV1 = """
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "aicc.reading.exam/1",
  "title": "Neutral Reading exam (AI Command Centre foundation schema)",
  "description": "Shape only. Part A 20, Part B 6 and Part C 16 items (42 in all) are enforced by the generic validators. No blueprint, difficulty or style rule is encoded here.",
  "type": "object",
  "required": ["schemaVersion", "examId", "title", "parts"],
  "properties": {
    "schemaVersion": { "const": "aicc.reading.exam/1" },
    "examId": { "type": "string", "minLength": 1 },
    "title": { "type": "string", "minLength": 1 },
    "fixtureNotice": { "type": "string" },
    "provenance": { "$ref": "#/$defs/provenance" },
    "blueprintRef": { "type": "string", "description": "A reference to an approved blueprint. Empty or a placeholder until the owner supplies one." },
    "parts": { "type": "array", "minItems": 3, "maxItems": 3, "items": { "$ref": "#/$defs/part" } }
  },
  "$defs": {
    "provenance": {
      "type": "object",
      "required": ["suppliedBy"],
      "properties": { "suppliedBy": { "type": "string" }, "origin": { "type": "string" }, "note": { "type": "string" } }
    },
    "option": {
      "type": "object",
      "required": ["id", "text"],
      "properties": { "id": { "type": "string", "minLength": 1 }, "text": { "type": "string", "minLength": 1 } }
    },
    "evidenceSpan": {
      "type": "object",
      "required": ["textId", "start", "end"],
      "properties": {
        "textId": { "type": "string" },
        "start": { "type": "integer", "minimum": 0 },
        "end": { "type": "integer", "minimum": 1 },
        "quote": { "type": "string" }
      }
    },
    "text": {
      "type": "object",
      "required": ["textId", "body"],
      "properties": { "textId": { "type": "string", "minLength": 1 }, "title": { "type": "string" }, "body": { "type": "string", "minLength": 1 }, "sourceRef": { "type": "string" } }
    },
    "question": {
      "type": "object",
      "required": ["itemId", "number", "type", "stem", "key"],
      "properties": {
        "itemId": { "type": "string", "minLength": 1 },
        "number": { "type": "integer", "minimum": 1 },
        "textId": { "type": "string" },
        "skillTag": { "type": "string" },
        "type": { "enum": ["choice", "text"] },
        "stem": { "type": "string", "minLength": 1 },
        "options": { "type": "array", "minItems": 2, "items": { "$ref": "#/$defs/option" } },
        "key": { "type": "string", "minLength": 1 },
        "alternativeKeyChallenge": { "type": "string" },
        "rationale": { "type": "string" },
        "evidence": { "type": "array", "items": { "$ref": "#/$defs/evidenceSpan" } },
        "predictedDifficulty": { "type": "string", "description": "An estimate only. Never an empirical facility or discrimination value." },
        "questionOnlyOutcome": { "type": "string" }
      }
    },
    "part": {
      "type": "object",
      "required": ["partId", "code", "texts", "questions"],
      "properties": {
        "partId": { "type": "string", "minLength": 1 },
        "code": { "enum": ["A", "B", "C"] },
        "instructions": { "type": "string" },
        "texts": { "type": "array", "items": { "$ref": "#/$defs/text" } },
        "questions": { "type": "array", "items": { "$ref": "#/$defs/question" } }
      }
    }
  }
}
""";

    public const string ListeningExamV1 = """
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "aicc.listening.exam/1",
  "title": "Neutral Listening exam (AI Command Centre foundation schema)",
  "description": "Shape only. Part A 24, Part B 6 and Part C 12 items (42 in all), speaker ids, voice ids, segment times and evidence timestamps are enforced by the generic validators. No blueprint, difficulty or distractor rule is encoded here.",
  "type": "object",
  "required": ["schemaVersion", "examId", "title", "speakers", "voicePresets", "parts", "audioSegments"],
  "properties": {
    "schemaVersion": { "const": "aicc.listening.exam/1" },
    "examId": { "type": "string", "minLength": 1 },
    "title": { "type": "string", "minLength": 1 },
    "fixtureNotice": { "type": "string" },
    "provenance": { "$ref": "#/$defs/provenance" },
    "blueprintRef": { "type": "string" },
    "totalDurationSeconds": { "type": "number", "exclusiveMinimum": 0 },
    "speakers": { "type": "array", "items": { "$ref": "#/$defs/speaker" } },
    "voicePresets": { "type": "array", "items": { "$ref": "#/$defs/voicePreset" } },
    "parts": { "type": "array", "minItems": 3, "maxItems": 3, "items": { "$ref": "#/$defs/part" } },
    "audioSegments": { "type": "array", "items": { "$ref": "#/$defs/audioSegment" } }
  },
  "$defs": {
    "provenance": {
      "type": "object",
      "required": ["suppliedBy"],
      "properties": { "suppliedBy": { "type": "string" }, "origin": { "type": "string" }, "note": { "type": "string" } }
    },
    "option": {
      "type": "object",
      "required": ["id", "text"],
      "properties": { "id": { "type": "string", "minLength": 1 }, "text": { "type": "string", "minLength": 1 } }
    },
    "speaker": {
      "type": "object",
      "required": ["speakerId", "role"],
      "properties": { "speakerId": { "type": "string", "minLength": 1 }, "role": { "type": "string" }, "voicePresetId": { "type": "string" } }
    },
    "voicePreset": {
      "type": "object",
      "required": ["presetId", "voiceId"],
      "properties": {
        "presetId": { "type": "string", "minLength": 1 },
        "voiceId": { "type": "string", "minLength": 1, "description": "An opaque provider voice identifier." },
        "label": { "type": "string" },
        "licenceRef": { "type": "string" }
      }
    },
    "turn": {
      "type": "object",
      "required": ["turnId", "speakerId", "text"],
      "properties": { "turnId": { "type": "string", "minLength": 1 }, "speakerId": { "type": "string", "minLength": 1 }, "text": { "type": "string", "minLength": 1 } }
    },
    "audioSegment": {
      "type": "object",
      "required": ["segmentId", "speakerId", "audioFileName", "startSeconds", "endSeconds"],
      "properties": {
        "segmentId": { "type": "string", "minLength": 1 },
        "partId": { "type": "string" },
        "turnId": { "type": "string" },
        "speakerId": { "type": "string", "minLength": 1 },
        "voiceId": { "type": "string" },
        "audioFileName": { "type": "string", "minLength": 1 },
        "startSeconds": { "type": "number", "minimum": 0 },
        "endSeconds": { "type": "number", "exclusiveMinimum": 0 },
        "alignment": {
          "type": "array",
          "items": {
            "type": "object",
            "required": ["word", "startSeconds", "endSeconds"],
            "properties": { "word": { "type": "string" }, "startSeconds": { "type": "number" }, "endSeconds": { "type": "number" } }
          }
        }
      }
    },
    "evidence": {
      "type": "object",
      "required": ["turnId", "start", "end"],
      "properties": {
        "turnId": { "type": "string" },
        "start": { "type": "integer", "minimum": 0 },
        "end": { "type": "integer", "minimum": 1 },
        "quote": { "type": "string" },
        "startSeconds": { "type": "number", "minimum": 0 },
        "endSeconds": { "type": "number", "exclusiveMinimum": 0 }
      }
    },
    "item": {
      "type": "object",
      "required": ["itemId", "number", "type", "stem", "key"],
      "properties": {
        "itemId": { "type": "string", "minLength": 1 },
        "number": { "type": "integer", "minimum": 1 },
        "skillTag": { "type": "string" },
        "type": { "enum": ["choice", "text"] },
        "stem": { "type": "string", "minLength": 1 },
        "options": { "type": "array", "minItems": 2, "items": { "$ref": "#/$defs/option" } },
        "key": { "type": "string", "minLength": 1 },
        "alternativeKeyChallenge": { "type": "string" },
        "rationale": { "type": "string" },
        "evidence": { "type": "array", "items": { "$ref": "#/$defs/evidence" } },
        "predictedDifficulty": { "type": "string" },
        "questionOnlyOutcome": { "type": "string" }
      }
    },
    "part": {
      "type": "object",
      "required": ["partId", "code", "turns", "items"],
      "properties": {
        "partId": { "type": "string", "minLength": 1 },
        "code": { "enum": ["A", "B", "C"] },
        "instructions": { "type": "string" },
        "turns": { "type": "array", "items": { "$ref": "#/$defs/turn" } },
        "items": { "type": "array", "items": { "$ref": "#/$defs/item" } }
      }
    }
  }
}
""";
}

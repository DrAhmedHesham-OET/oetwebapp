using System.Globalization;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

public sealed record AiccFdIssue(string Severity, string Code, string Path, string Message);

public sealed record AiccFdCounts(int PartA, int PartB, int PartC, int Total);

public sealed record AiccFdReport(string Skill, string SchemaVersion, bool Ok, int Errors, int Warnings, AiccFdCounts Counts, IReadOnlyList<AiccFdIssue> Issues);

/// <summary>
/// Generic structure validators for the neutral Reading and Listening schemas (READ-BASE-04, LISTEN-BASE-05). They check only what is true of ANY exam of
/// this shape: required fields, the exact 20/6/16 and 24/6/12 structure, unique ids, contiguous numbering, option and key format, evidence references that
/// resolve, declared speakers, segment times that make sense and media references that are present. They contain NO content-specific rule (difficulty,
/// style, blueprint, distractor design, answer-position policy): those stay inactive, PENDING SOURCE, until the owner supplies and approves them.
/// Pure, so the on-demand self-check and the round trip drive the real code without a database.
/// </summary>
public static class AiccFdValidators
{
    public const string Error = "error";
    public const string Warning = "warning";

    private static readonly string[] PartOrder = ["A", "B", "C"];

    private sealed class Sink
    {
        public List<AiccFdIssue> Issues { get; } = [];
        public void Err(string code, string path, string message) => Issues.Add(new AiccFdIssue(Error, code, path, message));
        public void Warn(string code, string path, string message) => Issues.Add(new AiccFdIssue(Warning, code, path, message));
    }

    private static AiccFdReport Finish(string skill, string schemaVersion, Sink sink, AiccFdCounts counts)
    {
        var errors = sink.Issues.Count(i => i.Severity == Error);
        return new AiccFdReport(skill, schemaVersion, errors == 0, errors, sink.Issues.Count - errors, counts, sink.Issues);
    }

    private static string Id(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static int ExpectedCount(string code, bool reading) => code switch
    {
        "A" => reading ? AiccFdConstants.ReadingPartA : AiccFdConstants.ListeningPartA,
        "B" => reading ? AiccFdConstants.ReadingPartB : AiccFdConstants.ListeningPartB,
        "C" => reading ? AiccFdConstants.ReadingPartC : AiccFdConstants.ListeningPartC,
        _ => -1,
    };

    // ── Reading ─────────────────────────────────────────────────────────────

    public static AiccFdReport ValidateReading(string? contentJson) => ValidateReading(AiccFdJson.TryRead<AiccFdReadingExam>(contentJson));

    /// <summary>A document with a null where the schema needs an object (for example <c>"parts":[null]</c>) is reported as unreadable, never a server error.</summary>
    public static AiccFdReport ValidateReading(AiccFdReadingExam? exam)
    {
        try
        {
            return ValidateReadingCore(exam);
        }
        catch (NullReferenceException)
        {
            var sink = new Sink();
            sink.Err("schema_unreadable", "$", "The document contains an empty (null) entry where the schema needs an object, so it could not be checked.");
            return Finish("reading", AiccFdConstants.ReadingSchemaVersion, sink, new AiccFdCounts(0, 0, 0, 0));
        }
    }

    private static AiccFdReport ValidateReadingCore(AiccFdReadingExam? exam)
    {
        var sink = new Sink();
        if (exam is null)
        {
            sink.Err("schema_unreadable", "$", "The content is not a Reading exam in the neutral schema (it could not be read as one).");
            return Finish("reading", AiccFdConstants.ReadingSchemaVersion, sink, new AiccFdCounts(0, 0, 0, 0));
        }

        if (exam.SchemaVersion != AiccFdConstants.ReadingSchemaVersion)
            sink.Err("schema_version", "schemaVersion", $"The schema version must be '{AiccFdConstants.ReadingSchemaVersion}'; this document says '{exam.SchemaVersion}'.");
        if (string.IsNullOrWhiteSpace(exam.ExamId)) sink.Err("required", "examId", "An exam id is required.");
        if (string.IsNullOrWhiteSpace(exam.Title)) sink.Err("required", "title", "A title is required.");
        if (exam.Provenance is null || string.IsNullOrWhiteSpace(exam.Provenance.SuppliedBy)) sink.Warn("provenance_missing", "provenance", "No source provenance is recorded.");
        if (NoBlueprint(exam.BlueprintRef))
            sink.Warn("blueprint_unsupplied", "blueprintRef", "No approved blueprint reference. Content-specific blueprint checks are inactive (PENDING SOURCE).");

        var parts = exam.Parts ?? [];
        CheckPartCodes(parts.Select(p => p.Code).ToList(), sink);
        var textIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        var partIds = new HashSet<string>(StringComparer.Ordinal);
        var counts = new int[3];

        for (var pi = 0; pi < parts.Count; pi++)
        {
            var part = parts[pi];
            var partPath = $"parts[{pi}]";
            if (string.IsNullOrWhiteSpace(part.PartId)) sink.Err("required", $"{partPath}.partId", "A part id is required.");
            else if (!partIds.Add(part.PartId)) sink.Err("duplicate_id", $"{partPath}.partId", $"The part id '{part.PartId}' is used twice.");

            var texts = part.Texts ?? [];
            for (var ti = 0; ti < texts.Count; ti++)
            {
                var text = texts[ti];
                var textPath = $"{partPath}.texts[{ti}]";
                if (string.IsNullOrWhiteSpace(text.TextId)) sink.Err("required", $"{textPath}.textId", "A text id is required.");
                else if (!textIds.TryAdd(text.TextId, text.Body ?? "")) sink.Err("duplicate_id", $"{textPath}.textId", $"The text id '{text.TextId}' is used twice.");
                if (string.IsNullOrWhiteSpace(text.Body)) sink.Err("required", $"{textPath}.body", "The text body is empty.");
            }
        }

        // Numbering runs through the parts in A, B, C order, whatever order they are stored in.
        var ordered = parts.Select((p, i) => (Part: p, Index: i)).OrderBy(x => Math.Max(0, Array.IndexOf(PartOrder, x.Part.Code))).ThenBy(x => x.Index).ToList();
        var expectedNumber = 1;
        foreach (var (part, pi) in ordered)
        {
            var questions = part.Questions ?? [];
            var expected = ExpectedCount(part.Code, reading: true);
            var slot = Array.IndexOf(PartOrder, part.Code);
            if (slot >= 0) counts[slot] += questions.Count;
            if (expected >= 0 && questions.Count != expected)
                sink.Err("part_count", $"parts[{pi}].questions", $"Part {part.Code} has {questions.Count} item(s); the neutral structure requires exactly {expected}.");

            for (var qi = 0; qi < questions.Count; qi++)
            {
                var q = questions[qi];
                var path = $"parts[{pi}].questions[{qi}]";
                if (q.Number != expectedNumber) sink.Err("numbering", $"{path}.number", $"This item is numbered {q.Number}; the next number in sequence is {expectedNumber}.");
                expectedNumber++;
                CheckItemCommon(q.ItemId, q.Type, q.Stem, q.Key, q.Options, path, itemIds, sink);
                if (!string.IsNullOrWhiteSpace(q.TextId) && !textIds.ContainsKey(q.TextId))
                    sink.Err("text_ref_unresolved", $"{path}.textId", $"The item refers to the text '{q.TextId}', which does not exist.");

                var evidence = q.Evidence ?? [];
                if (evidence.Count == 0) sink.Warn("evidence_missing", $"{path}.evidence", "No evidence span is recorded for this item.");
                for (var ei = 0; ei < evidence.Count; ei++)
                {
                    var e = evidence[ei];
                    var ePath = $"{path}.evidence[{ei}]";
                    if (!textIds.TryGetValue(e.TextId ?? "", out var body))
                    {
                        sink.Err("evidence_text_unresolved", $"{ePath}.textId", $"The evidence refers to the text '{e.TextId}', which does not exist.");
                        continue;
                    }

                    CheckSpan(e.Start, e.End, e.Quote, body, ePath, sink);
                }
            }
        }

        var total = counts.Sum();
        if (total != AiccFdConstants.TotalItems) sink.Err("total_count", "parts", $"The exam has {total} item(s); the neutral structure requires {AiccFdConstants.TotalItems}.");
        return Finish("reading", AiccFdConstants.ReadingSchemaVersion, sink, new AiccFdCounts(counts[0], counts[1], counts[2], total));
    }

    // ── Listening ───────────────────────────────────────────────────────────

    public static AiccFdReport ValidateListening(string? contentJson, IReadOnlyCollection<string>? mediaIds = null, int toleranceMs = 50)
        => ValidateListening(AiccFdJson.TryRead<AiccFdListeningExam>(contentJson), mediaIds, toleranceMs);

    public static AiccFdReport ValidateListening(AiccFdListeningExam? exam, IReadOnlyCollection<string>? mediaIds = null, int toleranceMs = 50)
    {
        try
        {
            return ValidateListeningCore(exam, mediaIds, toleranceMs);
        }
        catch (NullReferenceException)
        {
            var sink = new Sink();
            sink.Err("schema_unreadable", "$", "The document contains an empty (null) entry where the schema needs an object, so it could not be checked.");
            return Finish("listening", AiccFdConstants.ListeningSchemaVersion, sink, new AiccFdCounts(0, 0, 0, 0));
        }
    }

    private static AiccFdReport ValidateListeningCore(AiccFdListeningExam? exam, IReadOnlyCollection<string>? mediaIds, int toleranceMs)
    {
        var sink = new Sink();
        if (exam is null)
        {
            sink.Err("schema_unreadable", "$", "The content is not a Listening exam in the neutral schema (it could not be read as one).");
            return Finish("listening", AiccFdConstants.ListeningSchemaVersion, sink, new AiccFdCounts(0, 0, 0, 0));
        }

        if (exam.SchemaVersion != AiccFdConstants.ListeningSchemaVersion)
            sink.Err("schema_version", "schemaVersion", $"The schema version must be '{AiccFdConstants.ListeningSchemaVersion}'; this document says '{exam.SchemaVersion}'.");
        if (string.IsNullOrWhiteSpace(exam.ExamId)) sink.Err("required", "examId", "An exam id is required.");
        if (string.IsNullOrWhiteSpace(exam.Title)) sink.Err("required", "title", "A title is required.");
        if (exam.Provenance is null || string.IsNullOrWhiteSpace(exam.Provenance.SuppliedBy)) sink.Warn("provenance_missing", "provenance", "No source provenance is recorded.");
        if (NoBlueprint(exam.BlueprintRef))
            sink.Warn("blueprint_unsupplied", "blueprintRef", "No approved blueprint reference. Content-specific blueprint checks are inactive (PENDING SOURCE).");

        var speakers = exam.Speakers ?? [];
        var speakerIds = new HashSet<string>(speakers.Select(s => s.SpeakerId ?? ""), StringComparer.Ordinal);
        var parts = exam.Parts ?? [];
        CheckPartCodes(parts.Select(p => p.Code).ToList(), sink);

        var turnText = new Dictionary<string, string>(StringComparer.Ordinal);
        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        var partIds = new HashSet<string>(StringComparer.Ordinal);
        var counts = new int[3];

        for (var pi = 0; pi < parts.Count; pi++)
        {
            var part = parts[pi];
            var partPath = $"parts[{pi}]";
            if (string.IsNullOrWhiteSpace(part.PartId)) sink.Err("required", $"{partPath}.partId", "A part id is required.");
            else if (!partIds.Add(part.PartId)) sink.Err("duplicate_id", $"{partPath}.partId", $"The part id '{part.PartId}' is used twice.");

            var turns = part.Turns ?? [];
            for (var ti = 0; ti < turns.Count; ti++)
            {
                var turn = turns[ti];
                var turnPath = $"{partPath}.turns[{ti}]";
                if (string.IsNullOrWhiteSpace(turn.TurnId)) sink.Err("required", $"{turnPath}.turnId", "A turn id is required.");
                else if (!turnText.TryAdd(turn.TurnId, turn.Text ?? "")) sink.Err("duplicate_id", $"{turnPath}.turnId", $"The turn id '{turn.TurnId}' is used twice.");
                if (string.IsNullOrWhiteSpace(turn.SpeakerId) || !speakerIds.Contains(turn.SpeakerId))
                    sink.Err("speaker_undeclared", $"{turnPath}.speakerId", $"The turn uses the speaker '{turn.SpeakerId}', who is not declared in the speakers list.");
                if (string.IsNullOrWhiteSpace(turn.Text)) sink.Err("required", $"{turnPath}.text", "The turn text is empty.");
            }
        }

        var ordered = parts.Select((p, i) => (Part: p, Index: i)).OrderBy(x => Math.Max(0, Array.IndexOf(PartOrder, x.Part.Code))).ThenBy(x => x.Index).ToList();
        var expectedNumber = 1;
        var anySegments = (exam.AudioSegments ?? []).Count > 0;
        foreach (var (part, pi) in ordered)
        {
            var items = part.Items ?? [];
            var expected = ExpectedCount(part.Code, reading: false);
            var slot = Array.IndexOf(PartOrder, part.Code);
            if (slot >= 0) counts[slot] += items.Count;
            if (expected >= 0 && items.Count != expected)
                sink.Err("part_count", $"parts[{pi}].items", $"Part {part.Code} has {items.Count} item(s); the neutral structure requires exactly {expected}.");

            for (var ii = 0; ii < items.Count; ii++)
            {
                var item = items[ii];
                var path = $"parts[{pi}].items[{ii}]";
                if (item.Number != expectedNumber) sink.Err("numbering", $"{path}.number", $"This item is numbered {item.Number}; the next number in sequence is {expectedNumber}.");
                expectedNumber++;
                CheckItemCommon(item.ItemId, item.Type, item.Stem, item.Key, item.Options, path, itemIds, sink);

                var evidence = item.Evidence ?? [];
                if (evidence.Count == 0) sink.Warn("evidence_missing", $"{path}.evidence", "No evidence span is recorded for this item.");
                for (var ei = 0; ei < evidence.Count; ei++)
                {
                    var e = evidence[ei];
                    var ePath = $"{path}.evidence[{ei}]";
                    if (!turnText.TryGetValue(e.TurnId ?? "", out var text))
                    {
                        sink.Err("evidence_turn_unresolved", $"{ePath}.turnId", $"The evidence refers to the turn '{e.TurnId}', which does not exist.");
                        continue;
                    }

                    CheckSpan(e.Start, e.End, e.Quote, text, ePath, sink);
                    if (e.StartSeconds.HasValue != e.EndSeconds.HasValue)
                        sink.Err("evidence_time_incomplete", ePath, "An evidence timestamp needs both a start and an end.");
                    else if (!e.StartSeconds.HasValue && anySegments)
                        sink.Warn("evidence_timestamp_missing", ePath, "The evidence has no audio timestamp, so click-to-seek cannot find it.");
                }
            }
        }

        var total = counts.Sum();
        if (total != AiccFdConstants.TotalItems) sink.Err("total_count", "parts", $"The exam has {total} item(s); the neutral structure requires {AiccFdConstants.TotalItems}.");

        // The audio side is checked by the same function the standalone manifest check uses.
        sink.Issues.AddRange(ValidateAudioManifest(AiccFdJson.ManifestOf(exam), mediaIds, toleranceMs));
        return Finish("listening", AiccFdConstants.ListeningSchemaVersion, sink, new AiccFdCounts(counts[0], counts[1], counts[2], total));
    }

    // ── Audio manifest (LISTEN-BASE-02 and 05) ──────────────────────────────

    public static IReadOnlyList<AiccFdIssue> ValidateAudioManifest(AiccFdAudioManifest? manifest, IReadOnlyCollection<string>? mediaIds, int toleranceMs = 50)
    {
        try
        {
            return ValidateAudioManifestCore(manifest, mediaIds, toleranceMs);
        }
        catch (NullReferenceException)
        {
            return [new AiccFdIssue(Error, "manifest_unreadable", "audio", "The manifest contains an empty (null) entry where the schema needs an object, so it could not be checked.")];
        }
    }

    private static IReadOnlyList<AiccFdIssue> ValidateAudioManifestCore(AiccFdAudioManifest? manifest, IReadOnlyCollection<string>? mediaIds, int toleranceMs)
    {
        var sink = new Sink();
        if (manifest is null)
        {
            sink.Err("manifest_unreadable", "audio", "The audio manifest could not be read.");
            return sink.Issues;
        }

        var tolerance = Math.Max(0, toleranceMs) / 1000.0;
        var speakers = manifest.Speakers ?? [];
        var presets = manifest.VoicePresets ?? [];
        var segments = manifest.Segments ?? [];
        var turnIds = new HashSet<string>(manifest.TurnIds ?? [], StringComparer.Ordinal);

        var presetById = new Dictionary<string, AiccFdVoicePreset>(StringComparer.Ordinal);
        for (var i = 0; i < presets.Count; i++)
        {
            var p = presets[i];
            var path = $"voicePresets[{i}]";
            if (string.IsNullOrWhiteSpace(p.PresetId)) sink.Err("required", $"{path}.presetId", "A voice preset id is required.");
            else if (!presetById.TryAdd(p.PresetId, p)) sink.Err("duplicate_id", $"{path}.presetId", $"The voice preset '{p.PresetId}' is declared twice.");
            if (string.IsNullOrWhiteSpace(p.VoiceId)) sink.Err("voice_id_missing", $"{path}.voiceId", "A voice id is required (an opaque provider identifier).");
        }

        var speakerById = new Dictionary<string, AiccFdSpeaker>(StringComparer.Ordinal);
        for (var i = 0; i < speakers.Count; i++)
        {
            var s = speakers[i];
            var path = $"speakers[{i}]";
            if (string.IsNullOrWhiteSpace(s.SpeakerId)) sink.Err("required", $"{path}.speakerId", "A speaker id is required.");
            else if (!speakerById.TryAdd(s.SpeakerId, s)) sink.Err("duplicate_id", $"{path}.speakerId", $"The speaker '{s.SpeakerId}' is declared twice.");
            if (!string.IsNullOrWhiteSpace(s.VoicePresetId) && !presetById.ContainsKey(s.VoicePresetId))
                sink.Err("preset_unresolved", $"{path}.voicePresetId", $"The speaker uses the voice preset '{s.VoicePresetId}', which is not declared.");
        }

        var total = manifest.TotalDurationSeconds;
        if (segments.Count > 0 && total is null) sink.Warn("duration_unknown", "totalDurationSeconds", "No total duration is recorded, so segment times cannot be checked against it.");
        if (total.HasValue && total.Value <= 0) sink.Err("duration_invalid", "totalDurationSeconds", "The total duration must be greater than zero.");

        var segmentIds = new HashSet<string>(StringComparer.Ordinal);
        // One turn can be split over several segments (a long turn rendered in pieces): the audio of a turn is the whole stretch from its first
        // segment's start to its last segment's end, so evidence anywhere in the turn is found.
        var turnAudio = new Dictionary<string, (double Start, double End)>(StringComparer.Ordinal);
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            var path = $"audioSegments[{i}]";
            if (string.IsNullOrWhiteSpace(seg.SegmentId)) sink.Err("required", $"{path}.segmentId", "A segment id is required.");
            else if (!segmentIds.Add(seg.SegmentId)) sink.Err("duplicate_id", $"{path}.segmentId", $"The segment id '{seg.SegmentId}' is used twice.");

            if (string.IsNullOrWhiteSpace(seg.SpeakerId) || !speakerById.ContainsKey(seg.SpeakerId))
                sink.Err("speaker_undeclared", $"{path}.speakerId", $"The segment uses the speaker '{seg.SpeakerId}', who is not declared.");
            else if (!string.IsNullOrWhiteSpace(seg.VoiceId))
            {
                var preset = presetById.GetValueOrDefault(speakerById[seg.SpeakerId].VoicePresetId ?? "");
                if (preset is not null && !string.Equals(preset.VoiceId, seg.VoiceId, StringComparison.Ordinal))
                    sink.Warn("voice_speaker_mismatch", $"{path}.voiceId", $"The segment voice '{seg.VoiceId}' is not the voice of the speaker's preset '{preset.PresetId}'.");
            }

            if (!string.IsNullOrWhiteSpace(seg.VoiceId) && !presets.Any(p => string.Equals(p.VoiceId, seg.VoiceId, StringComparison.Ordinal)))
                sink.Err("voice_undeclared", $"{path}.voiceId", $"The voice id '{seg.VoiceId}' is not one of the declared voice presets.");

            if (!string.IsNullOrWhiteSpace(seg.TurnId))
            {
                if (!turnIds.Contains(seg.TurnId)) sink.Err("turn_unresolved", $"{path}.turnId", $"The segment refers to the turn '{seg.TurnId}', which does not exist.");
                else turnAudio[seg.TurnId] = turnAudio.TryGetValue(seg.TurnId, out var span)
                    ? (Math.Min(span.Start, seg.StartSeconds), Math.Max(span.End, seg.EndSeconds))
                    : (seg.StartSeconds, seg.EndSeconds);
            }

            if (seg.StartSeconds < 0) sink.Err("time_negative", $"{path}.startSeconds", "A segment cannot start before zero.");
            if (seg.EndSeconds <= seg.StartSeconds) sink.Err("time_order", $"{path}.endSeconds", $"The segment ends ({F(seg.EndSeconds)} s) at or before it starts ({F(seg.StartSeconds)} s).");
            if (total is { } t && seg.EndSeconds > t + tolerance) sink.Err("beyond_duration", $"{path}.endSeconds", $"The segment ends at {F(seg.EndSeconds)} s, after the total duration of {F(t)} s.");

            if (string.IsNullOrWhiteSpace(seg.AudioFileName)) sink.Err("media_missing", $"{path}.audioFileName", "The segment names no audio file.");
            else
            {
                if (seg.AudioFileName.StartsWith(AiccFdConstants.PlaceholderMediaPrefix, StringComparison.OrdinalIgnoreCase))
                    sink.Warn("media_placeholder", $"{path}.audioFileName", "This is a placeholder media reference: no real audio has been supplied.");
                if (mediaIds is not null && !mediaIds.Contains(seg.AudioFileName, StringComparer.Ordinal))
                    sink.Err("media_not_found", $"{path}.audioFileName", $"The audio file '{seg.AudioFileName}' is not in the list of available media.");
            }

            var words = seg.Alignment ?? [];
            for (var wi = 0; wi < words.Count; wi++)
            {
                var w = words[wi];
                if (w.EndSeconds <= w.StartSeconds || w.StartSeconds < seg.StartSeconds - tolerance || w.EndSeconds > seg.EndSeconds + tolerance)
                    sink.Err("alignment_range", $"{path}.alignment[{wi}]", $"The word '{w.Word}' ({F(w.StartSeconds)} to {F(w.EndSeconds)} s) is not inside its segment ({F(seg.StartSeconds)} to {F(seg.EndSeconds)} s).");
            }
        }

        // The same speaker cannot be heard twice at once.
        foreach (var group in segments.Where(s => !string.IsNullOrWhiteSpace(s.SpeakerId)).GroupBy(s => s.SpeakerId, StringComparer.Ordinal))
        {
            var sorted = group.OrderBy(s => s.StartSeconds).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                if (sorted[i].StartSeconds < sorted[i - 1].EndSeconds - tolerance)
                    sink.Err("segment_overlap", "audioSegments", $"Segments '{sorted[i - 1].SegmentId}' and '{sorted[i].SegmentId}' overlap for the speaker '{group.Key}'.");
            }
        }

        var evidence = manifest.EvidenceTimestamps ?? [];
        for (var i = 0; i < evidence.Count; i++)
        {
            var e = evidence[i];
            var path = $"evidenceTimestamps[{i}]";
            if (string.IsNullOrWhiteSpace(e.TurnId) || !turnIds.Contains(e.TurnId))
            {
                sink.Err("evidence_turn_unresolved", $"{path}.turnId", $"The evidence timestamp refers to the turn '{e.TurnId}', which does not exist.");
                continue;
            }

            if (e.StartSeconds < 0 || e.EndSeconds <= e.StartSeconds)
                sink.Err("evidence_time_order", path, $"The evidence timestamp {F(e.StartSeconds)} to {F(e.EndSeconds)} s is not a valid range.");
            if (total is { } t2 && e.EndSeconds > t2 + tolerance) sink.Err("beyond_duration", path, $"The evidence ends at {F(e.EndSeconds)} s, after the total duration of {F(t2)} s.");
            if (turnAudio.TryGetValue(e.TurnId, out var audio))
            {
                if (e.StartSeconds < audio.Start - tolerance || e.EndSeconds > audio.End + tolerance)
                    sink.Err("evidence_outside_segment", path, $"The evidence ({F(e.StartSeconds)} to {F(e.EndSeconds)} s) is not inside the audio of its turn ({F(audio.Start)} to {F(audio.End)} s).");
            }
            else
            {
                sink.Warn("evidence_turn_without_audio", path, $"The turn '{e.TurnId}' has no audio segment, so this timestamp cannot be confirmed.");
            }
        }

        return sink.Issues;
    }

    // ── Shared pieces ───────────────────────────────────────────────────────

    private static string F(double seconds) => seconds.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>True when there is no real blueprint reference (empty, or a placeholder such as the one the neutral fixture carries).</summary>
    private static bool NoBlueprint(string? reference)
        => string.IsNullOrWhiteSpace(reference) || reference.StartsWith(AiccFdConstants.PlaceholderMediaPrefix, StringComparison.OrdinalIgnoreCase);

    private static void CheckPartCodes(IReadOnlyList<string> codes, Sink sink)
    {
        foreach (var code in PartOrder)
        {
            var n = codes.Count(c => c == code);
            if (n == 0) sink.Err("part_missing", "parts", $"Part {code} is missing.");
            else if (n > 1) sink.Err("part_duplicate", "parts", $"Part {code} appears {n} times.");
        }

        foreach (var code in codes.Where(c => !PartOrder.Contains(c)))
            sink.Err("part_code", "parts", $"'{code}' is not a part code (A, B or C).");
    }

    /// <summary>Required fields, the type, unique item ids, and option and key format for one item of either skill.</summary>
    private static void CheckItemCommon(string itemId, string type, string stem, string key, List<AiccFdOption>? options, string path, HashSet<string> itemIds, Sink sink)
    {
        if (string.IsNullOrWhiteSpace(itemId)) sink.Err("required", $"{path}.itemId", "An item id is required.");
        else if (!itemIds.Add(itemId)) sink.Err("duplicate_id", $"{path}.itemId", $"The item id '{itemId}' is used twice.");
        if (string.IsNullOrWhiteSpace(stem)) sink.Err("required", $"{path}.stem", "The question is empty.");
        if (string.IsNullOrWhiteSpace(key)) sink.Err("required", $"{path}.key", "The answer key is empty.");

        var opts = options ?? [];
        if (type == AiccFdConstants.TypeChoice)
        {
            if (opts.Count < 2) sink.Err("options_required", $"{path}.options", "A choice item needs at least two options.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < opts.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(opts[i].Id)) sink.Err("required", $"{path}.options[{i}].id", "An option id is required.");
                else if (!ids.Add(opts[i].Id)) sink.Err("duplicate_id", $"{path}.options[{i}].id", $"The option id '{opts[i].Id}' is used twice in this item.");
                if (string.IsNullOrWhiteSpace(opts[i].Text)) sink.Err("required", $"{path}.options[{i}].text", "An option text is required.");
            }

            if (!string.IsNullOrWhiteSpace(key) && opts.Count > 0 && !ids.Contains(key))
                sink.Err("key_not_option", $"{path}.key", $"The key '{key}' is not one of the option ids ({string.Join(", ", opts.Select(o => o.Id))}).");
        }
        else if (type == AiccFdConstants.TypeText)
        {
            if (opts.Count > 0) sink.Warn("options_ignored", $"{path}.options", "A text item has options, which will be ignored.");
        }
        else
        {
            sink.Err("type_invalid", $"{path}.type", $"The item type must be 'choice' or 'text'; this one is '{type}'.");
        }
    }

    private static void CheckSpan(int start, int end, string? quote, string body, string path, Sink sink)
    {
        if (start < 0 || end <= start || end > body.Length)
        {
            sink.Err("evidence_range", path, $"The evidence span {Id(start)} to {Id(end)} is not inside the source text (length {Id(body.Length)}).");
            return;
        }

        if (!string.IsNullOrEmpty(quote) && !string.Equals(body.Substring(start, end - start), quote, StringComparison.Ordinal))
            sink.Err("evidence_quote_mismatch", $"{path}.quote", "The quotation is not the words at that span of the source text.");
    }
}

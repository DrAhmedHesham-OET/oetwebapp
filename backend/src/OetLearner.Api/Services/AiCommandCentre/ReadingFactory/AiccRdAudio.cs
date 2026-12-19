using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.Listening;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;
using static OetLearner.Api.Services.AiCommandCentre.ReadingFactory.AiccRdText;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

public sealed record AiccRdAudioBody(string? VersionA, string? VersionB, string? VersionC, string? PlanJson, bool ConfirmPaid = false, string? SampleApproval = null);

public sealed record AiccRdAudioEstimate(int Segments, int Characters, decimal EstimatedUsd, IReadOnlyList<string> Issues);

public sealed record AiccRdAudioRun(string JobId, string Status, string? Error, DateTimeOffset CreatedAt, string? Verdict, IReadOnlyList<string> Files);

public sealed record AiccRdAudioFile(Stream Content, string ContentType, string FileName);

public sealed record AiccRdAudioEntry(string? Type, string? Text, string? Id, double Seconds);

/// <summary>The cast and programme sheet the owner uploads: voices, settings, narrator lines, pauses and tones. It is data, never code.</summary>
public sealed class AiccRdAudioPlan
{
    public string? Version { get; init; }
    public string? Model { get; init; }

    /// <summary>The conversation model for the extracts. Blank uses the admin setting.</summary>
    public string? DialogueModel { get; init; }

    public double DialogueStability { get; init; } = 0.5;
    public double Stability { get; init; } = 0.40;
    public double Similarity { get; init; } = 0.75;
    public double Style { get; init; } = 0.25;
    public bool SpeakerBoost { get; init; } = true;

    /// <summary>Voice ids by "narrator", by "extractId:speaker" or by speaker label.</summary>
    public Dictionary<string, string> Voices { get; init; } = new();

    public List<AiccRdAudioEntry> Timeline { get; init; } = [];

    /// <summary>The approval samples (Listening rulebook WF-04): only the first conversation request of each extract the sheet names is voiced, and extracts may be left out.</summary>
    public bool Sample { get; init; }

    /// <summary>Level of the quiet noise bed under the whole programme, so it never drops to digital silence.</summary>
    public double RoomToneDb { get; init; } = -72;

    public double MaxPausesPerMinute { get; init; } = 15;
    public double ToneHz { get; init; } = 600;
    public double ToneSeconds { get; init; } = 0.93;
    public double Lufs { get; init; } = -16;
    public double TruePeakDb { get; init; } = -1.5;
    public double MinSeconds { get; init; }
    public double MaxSeconds { get; init; }
    public double MinTranscriptMatch { get; init; } = 0.94;
}

/// <summary>One dialogue turn, or one narrator line, pause or tone, with where it landed in the programme.</summary>
internal sealed class AiccRdAudioSegment(string kind, string? extract, string? speaker, string? voice, string text, double seconds)
{
    public string Kind { get; } = kind;
    public string? Extract { get; } = extract;
    public string? Speaker { get; } = speaker;
    public string? Voice { get; } = voice;
    public string Text { get; } = text;
    public double Seconds { get; } = seconds;
    public double Start { get; set; }
    public double End { get; set; }
    public bool Cached { get; set; }
}

internal sealed record AiccRdAudioPart(string Letter, string VersionId, string ContentSha, JsonObject Paper);

internal static class AiccRdAudioLayout
{
    internal static readonly Regex Turn = new(@"^([^:]{1,40}):\s+(.+)$", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly JsonSerializerOptions PlanJson = new() { PropertyNameCaseInsensitive = true };

    public static AiccRdAudioPlan Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 200_000)
            throw ApiException.Validation("aicc_rd_audio_plan", "Upload the cast and programme sheet (a JSON file of at most 200,000 characters).");
        try
        {
            return JsonSerializer.Deserialize<AiccRdAudioPlan>(json, PlanJson) ?? throw new JsonException("The file is empty.");
        }
        catch (JsonException ex)
        {
            throw ApiException.Validation("aicc_rd_audio_plan", "The cast and programme sheet is not readable JSON: " + ex.Message);
        }
    }

    /// <summary>The programme in playing order, and everything that stops it from being made.</summary>
    public static (List<AiccRdAudioSegment> Segments, List<string> Issues) Build(AiccRdAudioPlan plan, IReadOnlyList<AiccRdAudioPart> parts)
    {
        var issues = new List<string>();
        var segments = new List<AiccRdAudioSegment>();
        // A repeated id is the paper check's finding, not a crash here.
        var texts = parts.SelectMany(p => Objects(p.Paper["texts"])).GroupBy(t => Str(t, "id") ?? "", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var voices = plan.Voices ?? new Dictionary<string, string>();
        string? Voice(string key) => voices.TryGetValue(key, out var id) && !string.IsNullOrWhiteSpace(id) ? id.Trim() : null;

        foreach (var entry in plan.Timeline ?? [])
        {
            switch (entry.Type?.Trim().ToLowerInvariant())
            {
                case "say":
                    if (string.IsNullOrWhiteSpace(entry.Text) || entry.Text.Length > 1000) issues.Add("A narrator line is empty or longer than 1,000 characters.");
                    else if (Voice("narrator") is not { } narrator) issues.Add("No voice id for \"narrator\".");
                    else segments.Add(new AiccRdAudioSegment("speech", null, "Narrator", narrator, entry.Text.Trim(), 0));
                    break;
                case "pause":
                    if (entry.Seconds is <= 0 or > 600) issues.Add("A pause is not between 0 and 600 seconds.");
                    else segments.Add(new AiccRdAudioSegment("silence", null, null, null, "", entry.Seconds));
                    break;
                case "tone":
                    segments.Add(new AiccRdAudioSegment("tone", null, null, null, "", Math.Clamp(plan.ToneSeconds, 0.1, 5)));
                    break;
                case "extract":
                    var extract = entry.Id?.Trim() ?? "";
                    if (!texts.TryGetValue(extract, out var text)) { issues.Add($"The sheet names an extract the drafts do not have: {extract}."); break; }
                    if (!used.Add(extract)) { issues.Add($"Extract {extract} is played twice."); break; }
                    var first = segments.Count;
                    foreach (var line in (Str(text, "body") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var turn = Turn.Match(line);
                        if (!turn.Success) { issues.Add($"Extract {extract} has a line without a speaker name."); continue; }
                        var speaker = turn.Groups[1].Value.Trim();
                        var voice = Voice(extract + ":" + speaker) ?? Voice(speaker);
                        if (voice is null) { issues.Add($"No voice id for \"{extract}:{speaker}\"."); continue; }
                        var words = turn.Groups[2].Value.Trim();
                        if (words.Length > Tunables.AiccListeningAudioSectionChars.Value)
                            issues.Add($"A turn in {extract} is longer than one conversation request takes ({Tunables.AiccListeningAudioSectionChars.Value} characters).");
                        segments.Add(new AiccRdAudioSegment("speech", extract, speaker, voice, words, 0));
                    }

                    // A sample stops at the first request boundary, so the full run reuses what was already paid for.
                    if (plan.Sample && segments.Count > first)
                    {
                        var keep = first + Sections(segments.Skip(first).ToList()).First().Count;
                        segments.RemoveRange(keep, segments.Count - keep);
                    }

                    break;
                default:
                    issues.Add("A timeline entry has a type that is not say, pause, tone or extract.");
                    break;
            }
        }

        if (!plan.Sample) issues.AddRange(texts.Keys.Where(id => !used.Contains(id)).Select(id => $"Extract {id} is not in the programme."));
        if (segments.Count == 0) issues.Add("The programme is empty.");
        if (segments.Count > 1500) issues.Add("The programme has more than 1,500 segments.");
        if (segments.Where(s => s.Kind == "silence").Sum(s => s.Seconds) > 3600) issues.Add("The sheet's pauses add up to more than an hour.");
        if (plan.Lufs is < -70 or > -5 || plan.TruePeakDb is < -9 or > 0) issues.Add("The sheet's lufs must be -70 to -5 and truePeakDb -9 to 0.");
        var characters = Characters(segments);
        // Owner ceilings (18 Dec 2026): sample and full runs have their own limit; the older single limit stays as the absolute cap above both.
        var limit = Math.Min(plan.Sample ? Tunables.AiccListeningAudioSampleMaxChars.Value : Tunables.AiccListeningAudioFullMaxChars.Value, Tunables.AiccListeningAudioMaxChars.Value);
        if (characters > limit)
            issues.Add($"The script is {characters} characters, above the limit of {limit} for a {(plan.Sample ? "sample" : "full")} run (the lower of the {(plan.Sample ? "sample" : "full")} limit {(plan.Sample ? Tunables.AiccListeningAudioSampleMaxChars.Value : Tunables.AiccListeningAudioFullMaxChars.Value)} and the absolute ceiling {Tunables.AiccListeningAudioMaxChars.Value}; both are on Admin > Settings > All backend tunables).");
        return (segments, issues.Distinct().ToList());
    }

    /// <summary>Consecutive turns in pieces no longer than the voice service takes in one conversation request.</summary>
    public static IEnumerable<List<AiccRdAudioSegment>> Sections(IReadOnlyList<AiccRdAudioSegment> turns)
    {
        var limit = Tunables.AiccListeningAudioSectionChars.Value;
        var section = new List<AiccRdAudioSegment>();
        var length = 0;
        foreach (var turn in turns)
        {
            if (section.Count > 0 && length + turn.Text.Length > limit)
            {
                yield return section;
                section = [];
                length = 0;
            }

            section.Add(turn);
            length += turn.Text.Length;
        }

        if (section.Count > 0) yield return section;
    }

    public static int Characters(IEnumerable<AiccRdAudioSegment> segments) => segments.Where(s => s.Kind == "speech").Sum(s => s.Text.Length);

    public static decimal Estimate(int characters) => (decimal)Math.Round(characters * Tunables.AiTtsCostPer1kCharsUsd.Value / 1000d, 4);

    /// <summary>Reads the three versions and checks each is a Listening Factory draft of the right part. The four approved TB26 recordings are not factory drafts, so they cannot be chosen here.</summary>
    public static async Task<List<AiccRdAudioPart>> LoadAsync(LearnerDbContext db, IAiccAssetService assets, IReadOnlyList<string?> versionIds, CancellationToken ct)
    {
        var parts = new List<AiccRdAudioPart>();
        for (var i = 0; i < versionIds.Count; i++)
        {
            var letter = ((char)('A' + i)).ToString();
            var id = versionIds[i]?.Trim() ?? "";
            if (id.Length == 0) throw ApiException.Validation("aicc_rd_audio_parts", "Choose one version for each of Part A, B and C.");
            var content = await assets.GetVersionAsync(id, ct);
            if (!content.HashVerified) throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash.");
            var type = await db.AiccAssets.AsNoTracking().Where(a => a.Id == content.Version.AssetId).Select(a => a.AssetType).FirstOrDefaultAsync(ct);
            if (type?.StartsWith(AiccRd.ListeningAssetTypePrefix, StringComparison.Ordinal) != true)
                throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Listening Factory draft.");
            var paper = ParseObject(content.ContentJson) ?? throw ApiException.Conflict("aicc_rd_content_unreadable", "That version is not a factory paper.");
            if (AiccRdReport.PartOf(paper).Letter != letter || Objects(paper["items"]).Count == 0 || Objects(paper["texts"]).Count == 0)
                throw ApiException.Validation("aicc_rd_audio_parts", $"The version chosen for Part {letter} is not a Part {letter} paper.");
            parts.Add(new AiccRdAudioPart(letter, id, Sha(Encoding.UTF8.GetBytes(content.ContentJson)), paper));
        }

        return parts;
    }

    public static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

public interface IAiccRdAudioService
{
    Task<AiccRdAudioEstimate> EstimateAsync(AiccRdAudioBody body, CancellationToken ct);

    /// <summary>Queues the production job. It spends money, so it needs the switch, the confirmation and room under the spend limits.</summary>
    Task<string> StartAsync(AiccRdAudioBody body, AiccActor actor, CancellationToken ct);

    Task<IReadOnlyList<AiccRdAudioRun>> RunsAsync(CancellationToken ct);

    Task<AiccRdAudioFile> FileAsync(string jobId, string file, CancellationToken ct);
}

public sealed class AiccRdAudioService(
    LearnerDbContext db, IAiccAssetService assets, IAiccJobService jobs, IAiccSpendGuard guard, IAiccLedgerService ledger,
    IConversationOptionsProvider options, IFileStorage storage) : IAiccRdAudioService
{
    public async Task<AiccRdAudioEstimate> EstimateAsync(AiccRdAudioBody body, CancellationToken ct)
    {
        var plan = AiccRdAudioLayout.Parse(body.PlanJson);
        var parts = await AiccRdAudioLayout.LoadAsync(db, assets, [body.VersionA, body.VersionB, body.VersionC], ct);
        var (segments, issues) = AiccRdAudioLayout.Build(plan, parts);
        var characters = AiccRdAudioLayout.Characters(segments);
        return new AiccRdAudioEstimate(segments.Count(s => s.Kind == "speech"), characters, AiccRdAudioLayout.Estimate(characters), issues);
    }

    public async Task<string> StartAsync(AiccRdAudioBody body, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Producing Listening audio needs the Content Editor role.");
        if (!Tunables.AiccListeningAudioEnabled.Value)
            throw ApiException.Conflict("aicc_rd_audio_off",
                "Paid Listening audio is switched off. Turn on 'Listening factory: paid audio production' on the Tunables page once the spend is approved.");

        var estimate = await EstimateAsync(body, ct);
        if (estimate.Issues.Count > 0) throw ApiException.Validation("aicc_rd_audio_plan", string.Join(" ", estimate.Issues.Take(8)));
        if (!body.ConfirmPaid)
            throw ApiException.Conflict("aicc_confirm_required",
                $"This will send {estimate.Characters} characters to ElevenLabs, about USD {estimate.EstimatedUsd.ToString("0.00", CultureInfo.InvariantCulture)}, and have Gemini transcribe each extract to check it (billed separately). Confirm to continue.");
        var plan = AiccRdAudioLayout.Parse(body.PlanJson);
        if (!plan.Sample && string.IsNullOrWhiteSpace(body.SampleApproval))
            throw ApiException.Validation("aicc_sample_review", "Enter the review reference for the five approved voice samples.");
        if (string.IsNullOrWhiteSpace((await options.GetAsync(ct)).ElevenLabsApiKey))
            throw ApiException.Conflict("aicc_rd_audio_no_key", "ElevenLabs has no API key saved.");
        await guard.EnsureCanSpendAsync(AiccSkills.Listening, AiccPurposes.Generation, estimate.EstimatedUsd, ct);
        await ledger.EnsureFundedAsync("elevenlabs-tts", ct);

        var input = new JsonObject
        {
            ["versions"] = new JsonArray(body.VersionA!.Trim(), body.VersionB!.Trim(), body.VersionC!.Trim()),
            ["plan"] = body.PlanJson,
        };
        var job = await jobs.CreateAsync(new AiccCreateJobRequest(AiccAgentTypes.ListeningFactory, AiccRd.ListeningAudioJob,
            "rd-audio:" + Guid.NewGuid().ToString("N"), input.ToJsonString(), [AiccRd.StepAudio], null, estimate.EstimatedUsd, null), actor, ct);
        var now = DateTimeOffset.UtcNow;
        var confirmed = Confirmation([body.VersionA!.Trim(), body.VersionB!.Trim(), body.VersionC!.Trim()], body.PlanJson!);
        db.AiccDocuments.Add(new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocAudioConfirm, RefId = job.Job.Id, Status = "confirmed",
            BodyJson = new JsonObject { ["sha256"] = confirmed, ["sampleApproval"] = body.SampleApproval?.Trim() }.ToJsonString(), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        if (job.Job.Status == AiccJobStatuses.Queued) await jobs.RequestRunAsync(job.Job.Id, actor, ct);
        return job.Job.Id;
    }

    /// <summary>What was confirmed for payment: the three versions and the sheet, exactly.</summary>
    internal static string Confirmation(IReadOnlyList<string?> versionIds, string planText)
        => AiccRdAudioLayout.Sha(Encoding.UTF8.GetBytes(string.Join('|', versionIds) + "|" + planText));

    public async Task<IReadOnlyList<AiccRdAudioRun>> RunsAsync(CancellationToken ct)
    {
        var rows = await db.AiccJobs.AsNoTracking().Where(j => j.AgentId == AiccAgentTypes.ListeningFactory && j.Kind == AiccRd.ListeningAudioJob)
            .OrderByDescending(j => j.CreatedAt).Take(20).Select(j => new { j.Id, j.Status, j.ErrorMessage, j.CreatedAt }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var docs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocAudio && d.RefId != null && ids.Contains(d.RefId))
            .Select(d => new { d.RefId, d.Status, d.BodyJson }).ToListAsync(ct);
        return rows.Select(r =>
        {
            var doc = docs.FirstOrDefault(d => d.RefId == r.Id);
            return new AiccRdAudioRun(r.Id, r.Status, r.ErrorMessage, r.CreatedAt, doc?.Status, Files(doc?.BodyJson));
        }).ToList();
    }

    public async Task<AiccRdAudioFile> FileAsync(string jobId, string file, CancellationToken ct)
    {
        var body = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocAudio && d.RefId == jobId).Select(d => d.BodyJson).FirstOrDefaultAsync(ct);
        // Only a name the run itself recorded can be read, so the file name cannot reach anything else.
        if (!Files(body).Contains(file, StringComparer.Ordinal)) throw ApiException.NotFound("aicc_rd_audio_file", "That run has no such file.");
        var type = Path.GetExtension(file) switch { ".mp3" => "audio/mpeg", ".wav" => "audio/wav", ".json" => "application/json", _ => "text/plain; charset=utf-8" };
        return new AiccRdAudioFile(await storage.OpenReadAsync(AiccRdAudioStep.Key(jobId, file), ct), type, file);
    }

    private static List<string> Files(string? body)
        => (ParseObject(body)?["files"] as JsonArray)?.Select(f => f?.ToString() ?? "").Where(f => f.Length > 0).ToList() ?? [];
}

/// <summary>
/// Voices each narrator line, and each extract as one conversation in sections (anything already voiced with the same voices, settings and
/// words comes from storage, so a re-run pays only for what changed or failed), joins them with the sheet's pauses and tones over a quiet
/// room-tone bed, levels the result to the sheet's loudness, and writes the programme, one stem per extract, the transcript, the production
/// manifest and the cue and QC report.
/// </summary>
public sealed class AiccRdAudioStep(
    LearnerDbContext db, IAiccAssetService assets, ElevenLabsListeningTtsSynthesisProvider voices, IConversationOptionsProvider options,
    IAiccLedgerService ledger, IAiccSpendGuard guard, IFileStorage storage, IOptions<SpeakingAudioAssessmentOptions> ffmpeg,
    IGeminiAudioTranscriber transcriber, IDirectAiCallRecorder usage, IAiccTransaction tx) : IAiccStepHandler
{
    private const int Rate = 16_000;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public string StepName => AiccRd.StepAudio;

    internal static string Key(string jobId, string file) => $"aicc/listening-audio/{jobId}/{file}";

    public async Task<AiccStepResult> ExecuteAsync(AiccStepContext ctx, CancellationToken ct)
    {
        try
        {
            return await ProduceAsync(ctx, ct);
        }
        catch (ApiException ex)
        {
            return new AiccStepResult(false, null, ex.Message, Retryable: ex.Retryable);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or SpeakingAudioTranscoderUnavailableException or Win32Exception)
        {
            return new AiccStepResult(false, null, ex.Message);
        }
    }

    private async Task<AiccStepResult> ProduceAsync(AiccStepContext ctx, CancellationToken ct)
    {
        if (!Tunables.AiccListeningAudioEnabled.Value)
            return new AiccStepResult(false, null, "Paid Listening audio is switched off.", Retryable: false);
        var input = ParseObject(ctx.Job.InputJson) ?? throw ApiException.Validation("aicc_rd_audio_plan", "The job has no input.");
        var planText = Str(input, "plan") ?? "";
        var plan = AiccRdAudioLayout.Parse(planText);
        var versionIds = (input["versions"] as JsonArray)?.Select(v => v?.ToString()).ToList() ?? [];
        var confirmation = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocAudioConfirm && d.RefId == ctx.Job.Id)
            .Select(d => d.BodyJson).FirstOrDefaultAsync(ct);
        if (Str(ParseObject(confirmation), "sha256") != AiccRdAudioService.Confirmation(versionIds, planText))
            return new AiccStepResult(false, null, "This job was not confirmed on the Listening audio card, so nothing is bought.", Retryable: false);
        var parts = await AiccRdAudioLayout.LoadAsync(db, assets, versionIds, ct);
        if (!plan.Sample)
        {
            if (string.IsNullOrWhiteSpace(Str(ParseObject(confirmation), "sampleApproval")))
                throw ApiException.Conflict("aicc_sample_review", "Record voice sample approval before producing full audio.");
            var reviews = await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccRd.DocSignoff && versionIds.Contains(d.RefId)).ToListAsync(ct);
            foreach (var part in parts)
            {
                var history = reviews.SingleOrDefault(d => d.RefId == part.VersionId)?.BodyJson;
                if (history is null || !AiccRdPaperGate.Reviewed(JsonSerializer.Deserialize<List<AiccRdSignoff>>(history) ?? [], false)
                    || AiccRdReport.PaperProblems(part.Paper).Count != 0)
                    throw ApiException.Conflict("aicc_audio_review", $"Complete the academic and clinical checks for Part {part.Letter} before full audio production.");
            }
        }
        var (segments, issues) = AiccRdAudioLayout.Build(plan, parts);
        if (issues.Count > 0) return new AiccStepResult(false, null, string.Join(" ", issues.Take(8)), Retryable: false);

        var settings = await options.GetAsync(ct);
        var model = !string.IsNullOrWhiteSpace(plan.Model) ? plan.Model.Trim()
            : !string.IsNullOrWhiteSpace(settings.ElevenLabsModel) ? settings.ElevenLabsModel : Tunables.ListeningElevenLabsFallbackModel.Value;
        await guard.EnsureCanSpendAsync(AiccSkills.Listening, AiccPurposes.Generation, AiccRdAudioLayout.Estimate(AiccRdAudioLayout.Characters(segments)), ct);
        await ledger.EnsureFundedAsync("elevenlabs-tts", ct);

        // Voice and join. Offsets are kept in samples so the cue times match the file.
        var dialogueModel = string.IsNullOrWhiteSpace(plan.DialogueModel) ? Tunables.AiccListeningAudioDialogueModel.Value : plan.DialogueModel.Trim();
        var dictionary = $"{settings.ElevenLabsPronunciationDictionaryId}:{settings.ElevenLabsPronunciationDictionaryVersionId}";
        var pcm = new MemoryStream();
        var paidCalls = 0;
        var paidCharacters = 0;
        var extracts = new Dictionary<string, (int From, int To)>();
        void Append(byte[] audio) => pcm.Write(audio, 0, audio.Length - audio.Length % 2);
        double At() => pcm.Length / 2d / Rate;
        async Task PaidAsync(string providerModel, int characters, int bytes, long milliseconds)
        {
            paidCalls++;
            paidCharacters += characters;
            await ledger.RecordAsync(new AiccLedgerEntry
            {
                AgentId = AiccAgentTypes.ListeningFactory, JobId = ctx.Job.Id, StepId = ctx.Step.Id, Kind = "voice", Provider = "elevenlabs-tts", Model = providerModel,
                InputUnits = characters, AudioSeconds = bytes / 2d / Rate, LatencyMs = (int)milliseconds, Status = "ok",
                EstimatedCostUsd = AiccRdAudioLayout.Estimate(characters), ActorId = ctx.Job.CreatedBy,
            }, CancellationToken.None);
        }
        async Task StopIfAskedAsync()
        {
            if (await StopReasonAsync(ctx.Job.Id, ct) is { } why) throw ApiException.Conflict("aicc_rd_audio_stopped", why);
        }

        // Reserve before each provider call. An unanswered request may still be billed.
        Task<AiccDocument> ReserveAsync(int chars) => tx.RunAsync(async () =>
        {
            var kind = plan.Sample ? "listening_sample_chars" : "listening_programme_chars";
            var limit = plan.Sample ? Tunables.AiccListeningAudioSampleMaxChars.Value : Tunables.AiccListeningAudioFullMaxChars.Value;
            var records = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == kind && d.Status == "reserved")
                .Select(d => d.BodyJson).ToListAsync(ct);
            var used = records.Sum(value => long.Parse(value, CultureInfo.InvariantCulture));
            if (used + chars > limit)
                throw ApiException.Conflict("aicc_audio_allowance", $"This request would exceed the {limit} character budget including retakes. {used} characters are reserved.");
            var now = DateTimeOffset.UtcNow;
            var reservation = new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = kind, RefId = ctx.Job.Id, Status = "reserved",
                BodyJson = chars.ToString(CultureInfo.InvariantCulture), CreatedBy = ctx.Job.CreatedBy, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccDocuments.Add(reservation);
            await db.SaveChangesAsync(ct);
            return reservation;
        }, ct);

        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (segment.Extract is { } name)
            {
                var turns = segments.Skip(i).TakeWhile(s => s.Extract == name).ToList();
                i += turns.Count - 1;
                var from = (int)pcm.Length;
                foreach (var section in AiccRdAudioLayout.Sections(turns))
                {
                    await StopIfAskedAsync();
                    var offset = At();
                    var watch = Stopwatch.StartNew();
                    var take = await DialogueTakeAsync(section, dialogueModel, plan.DialogueStability, dictionary, ReserveAsync,
                        bytes => PaidAsync(dialogueModel, section.Sum(s => s.Text.Length), bytes, watch.ElapsedMilliseconds), ct);
                    for (var t = 0; t < section.Count; t++)
                    {
                        section[t].Start = offset + take.Turns[t].Start;
                        section[t].End = offset + take.Turns[t].End;
                        section[t].Cached = !take.ProviderCalled;
                    }

                    Append(take.Audio);
                }

                // Every extract ends with at least 0.4 s of room tone after its last word.
                var trailing = At() - turns[^1].End;
                // Rounded, so the padding (and with it the stem) is the same wherever the extract starts.
                if (trailing < 0.45) Append(new byte[(int)Math.Round((0.45 - trailing) * Rate) * 2]);
                extracts[name] = (from, (int)pcm.Length);
                continue;
            }

            byte[] audio;
            if (segment.Kind == "silence") audio = new byte[(int)(segment.Seconds * Rate) * 2];
            else if (segment.Kind == "tone") audio = Tone(plan.ToneHz, segment.Seconds);
            else
            {
                await StopIfAskedAsync();
                var watch = Stopwatch.StartNew();
                (byte[] Audio, bool ProviderCalled) take;
                var reservation = await ReserveAsync(segment.Text.Length);
                try
                {
                    take = await voices.SynthesizeVoiceAsync(segment.Text, segment.Voice!, model, plan.Stability, plan.Similarity, plan.Style, plan.SpeakerBoost, false, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && (ex is TaskCanceledException
                    || ex is HttpRequestException { HttpRequestError: not (HttpRequestError.NameResolutionError or HttpRequestError.ProxyTunnelError) }))
                {
                    await PaidAsync(model, segment.Text.Length, 0, watch.ElapsedMilliseconds);
                    throw ApiException.Conflict("listening_line_unanswered",
                        "ElevenLabs did not finish answering and may still have charged for one narrator line. Resume the job only if you accept paying for it again.");
                }

                audio = take.Audio;
                segment.Cached = !take.ProviderCalled;
                if (take.ProviderCalled) await PaidAsync(model, segment.Text.Length, audio.Length, watch.ElapsedMilliseconds);
                else
                {
                    reservation.Status = "cached";
                    reservation.UpdatedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(CancellationToken.None);
                }
                if (audio.Length < 2) throw new InvalidOperationException("The voice provider returned no audio for one narrator line. Resume the job to try it again.");
            }

            segment.Start = At();
            Append(audio);
            segment.End = At();
        }

        var all = pcm.ToArray();
        // The transcript cache is keyed on the speech alone: the room tone under it changes when anything earlier changes length.
        var spoken = extracts.ToDictionary(e => e.Key, e => AiccRdAudioLayout.Sha(all[e.Value.From..e.Value.To]));
        AddRoomTone(all, plan.RoomToneDb);
        var files = new List<string>();
        async Task SaveAsync(string name, byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, writable: false);
            await storage.WriteAsync(Key(ctx.Job.Id, name), stream, ct);
            files.Add(name);
        }

        var checks = new JsonArray();
        void Check(string key, string result, string detail) => checks.Add(new JsonObject { ["key"] = key, ["result"] = result, ["detail"] = detail });

        var (mp3, lufs, peak) = await LevelAsync(all, plan, ct);
        await SaveAsync("programme.mp3", mp3);
        var seconds = all.Length / 2d / Rate;
        var level = lufs is { } loud && peak is { } tp && Math.Abs(loud - plan.Lufs) <= 1 && tp <= plan.TruePeakDb;
        Check("loudness", lufs is null ? AiccRdReport.NotRun : level ? AiccRdReport.Pass : AiccRdReport.Hold,
            lufs is null ? "ffmpeg reported no measurement." : FormattableString.Invariant($"{lufs:0.0} LUFS, true peak {peak:0.0} dBTP."));
        var inRange = (plan.MinSeconds <= 0 || seconds >= plan.MinSeconds) && (plan.MaxSeconds <= 0 || seconds <= plan.MaxSeconds);
        Check("duration", inRange ? AiccRdReport.Pass : AiccRdReport.Hold, FormattableString.Invariant($"{seconds / 60:0.0} minutes."));

        var shared = segments.Where(s => s.Voice is not null).GroupBy(s => s.Voice!)
            .Count(g => g.Select(s => s.Speaker == "Narrator" ? "narrator" : s.Extract + ":" + s.Speaker).Distinct().Count() > 1);
        Check("voices", shared == 0 ? AiccRdReport.Pass : AiccRdReport.Hold,
            shared == 0 ? "No voice is used for two speakers." : $"{shared} voice(s) are used for more than one speaker.");

        Check("mp3_length_tag", mp3.AsSpan(0, Math.Min(mp3.Length, 4096)).IndexOf("Info"u8) >= 0 || mp3.AsSpan(0, Math.Min(mp3.Length, 4096)).IndexOf("Xing"u8) >= 0
            ? AiccRdReport.Pass : AiccRdReport.Hold, "Players need the length tag to show the true duration and to seek.");
        var tones = segments.Count(s => s.Kind == "tone");
        Check("tones", tones == extracts.Count + 1 ? AiccRdReport.Pass : AiccRdReport.Hold, $"{tones} warning tones for {extracts.Count} extracts (one more than the extracts is expected).");
        var dialogues = parts.Where(p => p.Letter is "A" or "B").SelectMany(p => Objects(p.Paper["texts"])).Select(t => Str(t, "id") ?? "")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var busy = extracts.Where(e => dialogues.Contains(e.Key))
            .Select(e => (e.Key, PerMinute: PausesPerMinute(all.AsSpan(e.Value.From, e.Value.To - e.Value.From))))
            .Where(e => e.PerMinute > plan.MaxPausesPerMinute).Select(e => FormattableString.Invariant($"{e.Key} {e.PerMinute:0.0}")).ToList();
        Check("pauses_per_minute", busy.Count == 0 ? AiccRdReport.Pass : AiccRdReport.Hold,
            busy.Count == 0 ? "No Part A or B extract has more silent gaps a minute than the sheet allows." : "Too many silent gaps a minute: " + string.Join(", ", busy) + ".");

        RubricCheck(parts, segments, Check);
        var cues = Cues(parts, segments, Check);

        var transcript = new StringBuilder();
        foreach (var s in segments.Where(s => s.Kind == "speech"))
            transcript.Append('[').Append(Clock(s.Start)).Append("] ").Append(s.Speaker).Append(": ").Append(s.Text).Append('\n');
        await SaveAsync("transcript.txt", Encoding.UTF8.GetBytes(transcript.ToString()));

        var stems = new List<(string Extract, byte[] Wav, string Spoken)>();
        foreach (var (extract, range) in extracts)
        {
            var wav = Wav(all.AsSpan(range.From, range.To - range.From));
            stems.Add((extract, wav, spoken[extract]));
            await SaveAsync($"stem-{extract}.wav", wav);
        }

        await TranscriptCheckAsync(ctx, plan, parts, segments, stems, Check, ct);

        var manifest = new JsonObject
        {
            ["plan_version"] = plan.Version, ["plan_sha256"] = AiccRdAudioLayout.Sha(Encoding.UTF8.GetBytes(planText)),
            ["sources"] = new JsonArray(parts.Select(p => (JsonNode?)new JsonObject { ["part"] = p.Letter, ["version"] = p.VersionId, ["sha256"] = p.ContentSha }).ToArray()),
            ["model"] = model, ["stability"] = plan.Stability, ["similarity"] = plan.Similarity, ["style"] = plan.Style, ["speaker_boost"] = plan.SpeakerBoost,
            ["dialogue_model"] = dialogueModel, ["dialogue_stability"] = plan.DialogueStability, ["room_tone_db"] = plan.RoomToneDb,
            ["attempt"] = ctx.Step.AttemptCount, ["duration_seconds"] = Math.Round(seconds, 2), ["programme_sha256"] = AiccRdAudioLayout.Sha(mp3),
            ["paid_calls"] = paidCalls, ["paid_characters"] = paidCharacters, ["estimated_usd"] = (double)AiccRdAudioLayout.Estimate(paidCharacters),
            ["segments"] = new JsonArray(segments.Where(s => s.Kind == "speech").Select(s => (JsonNode?)new JsonObject
            {
                ["extract"] = s.Extract, ["speaker"] = s.Speaker, ["voice_id"] = s.Voice, ["characters"] = s.Text.Length,
                ["text_sha256"] = AiccRdAudioLayout.Sha(Encoding.UTF8.GetBytes(s.Text)), ["cached"] = s.Cached,
                ["start"] = Math.Round(s.Start, 2), ["end"] = Math.Round(s.End, 2),
            }).ToArray()),
        };
        await SaveAsync("manifest.json", Encoding.UTF8.GetBytes(manifest.ToJsonString(Indented)));

        if (plan.Sample) Check("sample_only", AiccRdReport.Hold, "These are the approval samples, not the paper's audio.");
        Check("human_listening_review", AiccRdReport.NotRun, "A person must listen to the whole programme before the owner approves it.");
        Check("benchmark_against_approved", AiccRdReport.NotRun, "Compare by ear against the four approved programmes; they are never changed.");
        var verdict = checks.Any(c => Str(c, "result") == AiccRdReport.Fail) ? AiccRdReport.Fail
            : checks.Any(c => Str(c, "result") == AiccRdReport.Hold) ? AiccRdReport.Hold : AiccRdReport.NotRun;
        var report = new JsonObject { ["verdict"] = verdict, ["checks"] = checks, ["cues"] = cues };
        await SaveAsync("cue-qc-report.json", Encoding.UTF8.GetBytes(report.ToJsonString(Indented)));

        var summary = new JsonObject
        {
            ["files"] = new JsonArray(files.Select(f => (JsonNode?)f).ToArray()),
            ["versions"] = new JsonArray(parts.Select(p => (JsonNode?)p.VersionId).ToArray()),
            ["duration_seconds"] = Math.Round(seconds, 2), ["paid_calls"] = paidCalls, ["sample"] = plan.Sample,
        };
        var now = DateTimeOffset.UtcNow;
        var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccRd.DocAudio && d.RefId == ctx.Job.Id, ct);
        if (doc is null)
        {
            doc = new AiccDocument { Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocAudio, RefId = ctx.Job.Id, CreatedBy = ctx.Job.CreatedBy, CreatedAt = now };
            db.AiccDocuments.Add(doc);
        }

        doc.Status = verdict;
        doc.BodyJson = summary.ToJsonString();
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new AiccStepResult(true, summary.ToJsonString());
    }

    /// <summary>One conversation section, from storage when the same turns, voices and settings were voiced before.</summary>
    private async Task<(byte[] Audio, IReadOnlyList<(double Start, double End)> Turns, bool ProviderCalled)> DialogueTakeAsync(
        List<AiccRdAudioSegment> section, string model, double stability, string dictionary, Func<int, Task> reserve, Func<int, Task> paid, CancellationToken ct)
    {
        var request = new JsonObject
        {
            ["model"] = model, ["stability"] = stability, ["dictionary"] = dictionary,
            ["turns"] = new JsonArray(section.Select(s => (JsonNode?)new JsonArray(s.Voice, s.Text)).ToArray()),
        };
        var key = "aicc/listening-audio/takes/" + AiccRdAudioLayout.Sha(Encoding.UTF8.GetBytes(request.ToJsonString()));
        if (await storage.ExistsAsync(key + ".pcm", ct) && await storage.ExistsAsync(key + ".json", ct))
        {
            var saved = JsonSerializer.Deserialize<List<double[]>>(await ReadAsync(key + ".json", ct));
            if (saved?.Count == section.Count && saved.All(t => t.Length == 2))
                return (await ReadAsync(key + ".pcm", ct), saved.Select(t => (t[0], t[1])).ToList(), false);
        }

        // The provider reports the charge itself, so it is on the spend ledger whatever happens to the answer or the storage.
        await reserve(section.Sum(s => s.Text.Length));
        var take = await voices.SynthesizeDialogueAsync(section.Select(s => (s.Voice!, s.Text)).ToList(), model, stability, paid, ct);
        await WriteAsync(key + ".pcm", take.Audio, CancellationToken.None);
        await WriteAsync(key + ".json", JsonSerializer.SerializeToUtf8Bytes(take.Turns.Select(t => new[] { t.Start, t.End })), CancellationToken.None);
        return (take.Audio, take.Turns, true);
    }

    private async Task<string?> StopReasonAsync(string jobId, CancellationToken ct)
    {
        if (!Tunables.AiccListeningAudioEnabled.Value) return "Paid Listening audio was switched off while the job ran.";
        return await db.AiccJobs.AsNoTracking().AnyAsync(j => j.Id == jobId && j.Status == AiccJobStatuses.Cancelled, ct) ? "The job was cancelled." : null;
    }

    private async Task<byte[]> ReadAsync(string key, CancellationToken ct)
    {
        await using var stream = await storage.OpenReadAsync(key, ct);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        return copy.ToArray();
    }

    private async Task WriteAsync(string key, byte[] bytes, CancellationToken ct)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        await storage.WriteAsync(key, stream, ct);
    }

    /// <summary>A continuous, very quiet noise bed, so there is never a run of digital silence. Seeded, so a rebuild is identical.</summary>
    private static void AddRoomTone(byte[] pcm, double decibels)
    {
        var amplitude = (int)Math.Max(1, Math.Round(short.MaxValue * Math.Pow(10, Math.Clamp(decibels, -96, -50) / 20)));
        var noise = new Random(1);
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i)) + noise.Next(-amplitude, amplitude + 1);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i), (short)Math.Clamp(sample, short.MinValue, short.MaxValue));
        }
    }

    /// <summary>Silent gaps of about 0.25 s or more per minute between the first and last speech (20 ms frames 30 dB below the speech level).</summary>
    internal static double PausesPerMinute(ReadOnlySpan<byte> pcm)
    {
        const int Frame = Rate / 50 * 2;
        var levels = new List<double>();
        for (var at = 0; at + Frame <= pcm.Length; at += Frame)
        {
            double sum = 0;
            for (var i = at; i < at + Frame; i += 2)
            {
                var value = BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]) / 32768d;
                sum += value * value;
            }

            levels.Add(10 * Math.Log10(sum / (Frame / 2) + 1e-12));
        }

        if (levels.Count == 0) return 0;
        var quiet = levels.Order().ElementAt((int)(levels.Count * 0.8)) - 30;
        var first = levels.FindIndex(l => l > quiet);
        var last = levels.FindLastIndex(l => l > quiet);
        if (first < 0 || last <= first) return 0;
        var pauses = 0;
        var run = 0;
        for (var i = first; i <= last; i++)
        {
            run = levels[i] <= quiet ? run + 1 : 0;
            if (run == 13) pauses++;
        }

        return pauses / ((last - first + 1) * 0.02 / 60);
    }

    /// <summary>What the question paper prints (part instructions, each recording's "You hear ..." lines, the closing line) is said word for word.</summary>
    private static void RubricCheck(IReadOnlyList<AiccRdAudioPart> parts, List<AiccRdAudioSegment> segments, Action<string, string, string> check)
    {
        static string Spoken(string? text) => " " + string.Join(' ', Words(text)) + " ";
        var narration = Spoken(string.Join(' ', segments.Where(s => s.Kind == "speech" && s.Extract is null).Select(s => s.Text)));
        var missing = new List<string>();
        foreach (var part in parts)
        {
            var lines = new List<(string Name, string? Line)>
            {
                ($"Part {part.Letter} instructions", Str(part.Paper, "rubric")), ($"Part {part.Letter} closing line", Str(part.Paper, "closing")),
            };
            var texts = Objects(part.Paper["texts"]);
            foreach (var text in texts)
            {
                var id = Str(text, "id") ?? "";
                // A Part B question prints its own "You hear ..." sentence at the start of its stem.
                var stem = Objects(part.Paper["items"]).Where(i => ReferenceEquals(AiccRdText.TextOf(texts, i), text)).Select(i => Str(i["revised"], "stem"))
                    .FirstOrDefault(v => v?.StartsWith("You hear", StringComparison.Ordinal) == true);
                lines.Add((id, Str(text, "context") ?? stem?.Split(". ")[0]));
            }

            missing.AddRange(lines.Where(l => string.IsNullOrWhiteSpace(l.Line) || !narration.Contains(Spoken(l.Line), StringComparison.Ordinal)).Select(l => l.Name));
        }

        check("printed_rubric", missing.Count == 0 ? AiccRdReport.Pass : AiccRdReport.Hold,
            missing.Count == 0 ? "The recording says the printed instructions word for word." : "Not printed, or not said as printed: " + string.Join(", ", missing) + ".");
    }

    /// <summary>One cue per question: the turn or turns in which its evidence is spoken, in the order the candidate meets them.</summary>
    internal static JsonArray Cues(IReadOnlyList<AiccRdAudioPart> parts, List<AiccRdAudioSegment> segments, Action<string, string, string> check)
    {
        var cues = new JsonArray();
        var missing = new List<int>();
        var repeated = new List<int>();
        var order = new List<int>();
        var together = new List<int>();
        foreach (var part in parts)
        {
            var texts = Objects(part.Paper["texts"]);
            double previousStart = -1;
            double previousEnd = -1;
            foreach (var item in Objects(part.Paper["items"]).OrderBy(i => Int(i, "number")))
            {
                var number = Int(item, "number") ?? 0;
                var extract = Str(AiccRdText.TextOf(texts, item), "id");
                var turns = segments.Where(s => s.Kind == "speech" && s.Extract is not null && string.Equals(s.Extract, extract, StringComparison.OrdinalIgnoreCase)).ToList();
                var offsets = new List<(int From, AiccRdAudioSegment Turn)>();
                var joined = new StringBuilder();
                foreach (var turn in turns)
                {
                    if (joined.Length > 0) joined.Append(' ');
                    offsets.Add((joined.Length, turn));
                    joined.Append(Normalise(turn.Text));
                }

                var quote = Str(item["evidence"], "quote");
                var whole = joined.ToString();
                // Longest first, so "senior nurse: " is not cut down to "senior ".
                var labels = turns.Select(t => Normalise(t.Speaker) + ": ").Distinct().OrderByDescending(l => l.Length).ToList();
                var fragments = (quote ?? "").Split(new[] { "...", "…" }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(f => labels.Aggregate(Normalise(f), (s, label) => s.Replace(label, "", StringComparison.Ordinal)))
                    .Where(f => f.Length > 0).ToList();
                var at = -1;
                var last = -1;
                foreach (var fragment in fragments)
                {
                    var found = whole.IndexOf(fragment, last + 1, StringComparison.Ordinal);
                    if (found < 0) { at = -1; break; }
                    if (at < 0) at = found;
                    last = found + fragment.Length - 1;
                }

                if (at < 0) { missing.Add(number); continue; }
                if (whole.IndexOf(fragments[0], at + 1, StringComparison.Ordinal) >= 0) repeated.Add(number);
                var first = offsets.Last(o => o.From <= at).Turn;
                var final = offsets.Last(o => o.From <= last).Turn;
                if (first.Start < previousStart) order.Add(number);
                // Two note gaps answered inside one turn leave no time to write the first.
                if (part.Letter == "A" && first.Start < previousEnd) together.Add(number);
                previousStart = first.Start;
                previousEnd = final.End;
                var revised = item["revised"] as JsonObject;
                cues.Add(new JsonObject
                {
                    ["kind"] = "answer", ["id"] = Str(item, "id"), ["question"] = number,
                    ["start"] = Math.Round(first.Start, 2), ["end"] = Math.Round(final.End, 2), ["text_or_answer"] = Str(revised, "key"),
                });
            }
        }

        static string Numbers(List<int> numbers) => numbers.Count == 0 ? "None." : "Questions " + string.Join(", ", numbers) + ".";
        check("cue_missing", missing.Count == 0 ? AiccRdReport.Pass : AiccRdReport.Fail, Numbers(missing));
        check("cue_repeated", repeated.Count == 0 ? AiccRdReport.Pass : AiccRdReport.Hold, Numbers(repeated));
        check("cue_order", order.Count == 0 ? AiccRdReport.Pass : AiccRdReport.Hold, Numbers(order));
        check("cue_part_a_same_turn", together.Count == 0 ? AiccRdReport.Pass : AiccRdReport.Hold, Numbers(together));
        return cues;
    }

    /// <summary>Hears each extract back and compares the words with the script. A shortfall is for a person to judge, so it is a HOLD.</summary>
    private async Task TranscriptCheckAsync(AiccStepContext ctx, AiccRdAudioPlan plan, IReadOnlyList<AiccRdAudioPart> parts, List<AiccRdAudioSegment> segments,
        List<(string Extract, byte[] Wav, string Spoken)> stems, Action<string, string, string> check, CancellationToken ct)
    {
        const string instruction = "Transcribe this recording word for word in British English. Write only the words spoken, with no speaker names, timestamps or comments.";
        try
        {
            if (!await transcriber.IsConfiguredAsync(ct))
            {
                check("transcript_match", AiccRdReport.NotRun, "No audio transcriber is configured.");
                return;
            }

            if (await guard.BudgetBlockAsync(0m, ct) is not null)
            {
                check("transcript_match", AiccRdReport.NotRun, "The spend limit is reached, so the recording was not transcribed.");
                return;
            }

            await ledger.EnsureFundedAsync(GeminiAudioTranscriber.Provider, ct);

            var low = new List<string>();
            var unheard = new List<int>();
            var unread = new List<string>();
            var unreadPartA = false;
            foreach (var (extract, wav, spoken) in stems)
            {
                var cache = "aicc/listening-audio/transcripts/" + spoken + ".txt";
                string text;
                if (await storage.ExistsAsync(cache, ct))
                {
                    text = Encoding.UTF8.GetString(await ReadAsync(cache, ct));
                }
                else
                {
                if (await StopReasonAsync(ctx.Job.Id, ct) is { } why)
                {
                    check("transcript_match", AiccRdReport.NotRun, why);
                    return;
                }

                var started = DateTimeOffset.UtcNow;
                var heard = await transcriber.TranscribeAsync(wav, "audio/wav", instruction, null, ct);
                await usage.RecordSuccessAsync(
                    new AiUsageContext(null, null, null, AiFeatureCodes.AdminListeningScriptTranscribe, null, "aicc-audio-qc", null, null, started),
                    GeminiAudioTranscriber.Provider, heard.Model, new AiUsage { PromptTokens = heard.PromptTokens, CompletionTokens = heard.CompletionTokens },
                    heard.LatencyMs, "aicc.listening.audio_qc", heard.CostUsd, CancellationToken.None);
                await ledger.RecordAsync(new AiccLedgerEntry
                {
                    AgentId = AiccAgentTypes.ListeningFactory, JobId = ctx.Job.Id, StepId = ctx.Step.Id, Kind = "audio", Provider = GeminiAudioTranscriber.Provider,
                    Model = heard.Model, InputUnits = heard.PromptTokens, OutputUnits = heard.CompletionTokens, LatencyMs = heard.LatencyMs, Status = "ok",
                    EstimatedCostUsd = heard.CostUsd, ActorId = ctx.Job.CreatedBy,
                }, CancellationToken.None);
                // A cut-off transcript is never kept: it would hold the programme for good.
                if (heard.FinishReason != "STOP")
                {
                    unread.Add($"{extract} ({heard.FinishReason})");
                    unreadPartA |= parts.Where(p => p.Letter == "A").SelectMany(p => Objects(p.Paper["texts"]))
                        .Any(t => string.Equals(Str(t, "id"), extract, StringComparison.OrdinalIgnoreCase));
                    continue;
                }

                text = heard.Text ?? "";
                await WriteAsync(cache, Encoding.UTF8.GetBytes(text), CancellationToken.None);
                }

                var said = Words(string.Join(' ', segments.Where(s => s.Kind == "speech" && s.Extract == extract).Select(s => s.Text)));
                var got = Words(text);
                var share = said.Count == 0 ? 0 : (double)CommonWords(said, got) / said.Count;
                if (share < plan.MinTranscriptMatch) low.Add(FormattableString.Invariant($"{extract} {share:P0}"));

                var gotText = " " + string.Join(' ', got) + " ";
                foreach (var paper in parts.Where(p => p.Letter == "A").Select(p => p.Paper))
                foreach (var item in Objects(paper["items"]))
                {
                    if (!string.Equals(Str(AiccRdText.TextOf(Objects(paper["texts"]), item), "id"), extract, StringComparison.OrdinalIgnoreCase)) continue;
                    var revised = item["revised"] as JsonObject;
                    var accepted = (revised?["accepted"] as JsonArray)?.Select(v => v?.ToString()).ToList() ?? [];
                    accepted.Add(Str(revised, "key"));
                    if (!accepted.Any(a => Words(a) is { Count: > 0 } w && gotText.Contains(" " + string.Join(' ', w) + " ", StringComparison.Ordinal)))
                        unheard.Add(Int(item, "number") ?? 0);
                }
            }

            var cut = unread.Count == 0 ? "" : "Not checked, the transcription stopped early: " + string.Join(", ", unread) + ".";
            check("transcript_match", low.Count > 0 ? AiccRdReport.Hold : unread.Count > 0 ? AiccRdReport.NotRun : AiccRdReport.Pass,
                string.Join(' ', new[] { low.Count > 0 ? "Below the sheet's share: " + string.Join(", ", low) + "." : unread.Count > 0 ? "" : "Every extract matches its script.", cut }.Where(x => x.Length > 0)));
            check("part_a_answers_heard", unheard.Count > 0 ? AiccRdReport.Hold : unreadPartA ? AiccRdReport.NotRun : AiccRdReport.Pass,
                unheard.Count > 0 ? "Not heard as written: questions " + string.Join(", ", unheard) + "." : unreadPartA ? cut : "Every Part A answer was heard.");
        }
        // The check is advisory: whatever goes wrong in it, the paid programme is kept.
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            check("transcript_match", AiccRdReport.NotRun, "The transcriber did not answer: " + ex.Message);
        }
    }

    private static List<string> Words(string? text)
        => Regex.Matches(Normalise(text), @"[\p{L}\p{N}]+(?:'[\p{L}]+)?", RegexOptions.None, TimeSpan.FromSeconds(2)).Select(m => m.Value).ToList();

    /// <summary>Longest common run of words in order (two rows of the usual table).</summary>
    internal static int CommonWords(List<string> a, List<string> b)
    {
        var previous = new int[b.Count + 1];
        var row = new int[b.Count + 1];
        foreach (var word in a)
        {
            for (var j = 1; j <= b.Count; j++)
                row[j] = word == b[j - 1] ? previous[j - 1] + 1 : Math.Max(previous[j], row[j - 1]);
            (previous, row) = (row, previous);
        }

        return previous[b.Count];
    }

    /// <summary>Two ffmpeg loudness passes to a 44.1 kHz mono 128 kbps MP3, then a third that measures what came out.</summary>
    private async Task<(byte[] Mp3, double? Lufs, double? Peak)> LevelAsync(byte[] pcm, AiccRdAudioPlan plan, CancellationToken ct)
    {
        string[] raw = ["-hide_banner", "-nostats", "-nostdin", "-f", "s16le", "-ar", Rate.ToString(CultureInfo.InvariantCulture), "-ac", "1", "-i", "pipe:0"];
        var target = FormattableString.Invariant($"loudnorm=I={plan.Lufs}:TP={plan.TruePeakDb}:LRA=11");
        var first = await MeasureAsync(pcm, [.. raw, "-af", target + ":print_format=json", "-f", "null", "-"], ct)
                    ?? throw new InvalidOperationException("ffmpeg reported no loudness measurement for the programme.");
        var filter = target + $":measured_I={Str(first, "input_i")}:measured_TP={Str(first, "input_tp")}:measured_LRA={Str(first, "input_lra")}"
                            + $":measured_thresh={Str(first, "input_thresh")}:offset={Str(first, "target_offset")}:linear=true";
        // Written to a file, not a pipe: ffmpeg can only add the length tag and seek table to a file it can rewind.
        var file = Path.Combine(Path.GetTempPath(), "aicc-programme-" + Guid.NewGuid().ToString("N") + ".mp3");
        byte[] mp3;
        try
        {
            await FfmpegAsync(pcm, [.. raw, "-af", filter, "-ar", "44100", "-ac", "1", "-c:a", "libmp3lame", "-b:a", "128k", "-f", "mp3", file], null, ct);
            mp3 = await File.ReadAllBytesAsync(file, ct);
        }
        finally
        {
            File.Delete(file);
        }

        var after = await MeasureAsync(mp3, ["-hide_banner", "-nostats", "-nostdin", "-i", "pipe:0", "-af", "loudnorm=print_format=json", "-f", "null", "-"], ct);
        return (mp3, Number(after, "input_i"), Number(after, "input_tp"));
    }

    private async Task<JsonObject?> MeasureAsync(byte[] audio, string[] arguments, CancellationToken ct)
    {
        using var log = new MemoryStream();
        await FfmpegAsync(audio, arguments, log, ct);
        var text = Encoding.UTF8.GetString(log.ToArray());
        var open = text.LastIndexOf('{');
        var close = text.LastIndexOf('}');
        return open >= 0 && close > open ? ParseObject(text[open..(close + 1)]) : null;
    }

    private async Task<byte[]> FfmpegAsync(byte[] audio, string[] arguments, Stream? log, CancellationToken ct)
    {
        using var source = new MemoryStream(audio, writable: false);
        return await FfmpegSpeakingAudioTranscoder.RunAsync(ffmpeg.Value.FfmpegPath, arguments, source,
            TimeSpan.FromSeconds(Tunables.AiccListeningAudioEncodeTimeoutSeconds.Value), ct, log);
    }

    private static double? Number(JsonObject? o, string name)
        => double.TryParse(Str(o, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private static byte[] Tone(double hz, double seconds)
    {
        var samples = (int)(seconds * Rate);
        var bytes = new byte[samples * 2];
        for (var i = 0; i < samples; i++)
        {
            // Short fades stop the click at each end.
            var fade = Math.Min(1d, Math.Min(i, samples - 1 - i) / (Rate * 0.01));
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)(Math.Sin(2 * Math.PI * Math.Clamp(hz, 100, 2000) * i / Rate) * fade * 8000));
        }

        return bytes;
    }

    private static byte[] Wav(ReadOnlySpan<byte> pcm)
    {
        var bytes = new byte[44 + pcm.Length];
        var head = bytes.AsSpan();
        "RIFF"u8.CopyTo(head);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], 36 + pcm.Length);
        "WAVEfmt "u8.CopyTo(head[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(head[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(head[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(head[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(head[24..], Rate);
        BinaryPrimitives.WriteInt32LittleEndian(head[28..], Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(head[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(head[34..], 16);
        "data"u8.CopyTo(head[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(head[40..], pcm.Length);
        pcm.CopyTo(head[44..]);
        return bytes;
    }

    private static string Clock(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss", CultureInfo.InvariantCulture);
}

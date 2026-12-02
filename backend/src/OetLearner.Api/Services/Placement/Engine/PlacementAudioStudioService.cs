using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Configuration;
using OetLearner.Api.Endpoints;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.Conversation.Tts;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// The admin side of audio variants (see <see cref="PlacementAudioCatalog"/>): list the recordings and their
/// variants, make a new variant of a script with chosen synthetic voices (ElevenLabs, the platform's existing
/// text-to-speech provider), and approve or reject it after a person has listened. Runs only on an admin
/// click: never on a schedule, never in CI, never for a candidate. A conversation is voiced by two voices
/// (speaker A and speaker B), a monologue or a prompt by one.
/// </summary>
public sealed class PlacementAudioStudioService
{
    // The sample rate of a clip is the one the voice provider really returned (24 kHz by default; see
    // FormatChain), stored with the clip; it is never assumed.
    // Admin-panel tunables (owner directive 2026-10-23).
    private static int GapMs => OetLearner.Api.Services.TunableConfig.Tunables.PlacementStudioGapMs.Value;
    private static int TailMs => OetLearner.Api.Services.TunableConfig.Tunables.PlacementStudioTailMs.Value;
    private static int MaxSegments => OetLearner.Api.Services.TunableConfig.Tunables.PlacementStudioMaxSegments.Value;
    private static int MaxSegmentChars => OetLearner.Api.Services.TunableConfig.Tunables.PlacementStudioMaxSegmentChars.Value;

    private static readonly Regex SpeakerTurn = new(
        @"(?<![A-Za-z0-9])(?<spk>[A-D]):\s*(?<text>.*?)(?=(?<![A-Za-z0-9])[A-D]:\s|\z)",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private readonly PlacementSeedBankProvider _banks;
    private readonly PlacementAudioCatalog _catalog;
    private readonly IFileStorage _storage;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IConversationOptionsProvider _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<PlacementAudioStudioService> _logger;

    public PlacementAudioStudioService(
        PlacementSeedBankProvider banks,
        PlacementAudioCatalog catalog,
        IFileStorage storage,
        IHttpClientFactory httpFactory,
        IConversationOptionsProvider options,
        TimeProvider clock,
        ILogger<PlacementAudioStudioService> logger)
    {
        _banks = banks;
        _catalog = catalog;
        _storage = storage;
        _httpFactory = httpFactory;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    private string Now() => _clock.GetUtcNow().ToString("o", CultureInfo.InvariantCulture);

    private sealed record AudioAsset(
        string AssetId, string Kind, string Band, string Script, int Speakers, double? OriginalDurationSec, bool ShippedAudio, string? PackId);

    /// <summary>Every recording that can have variants: the Listening stimuli and the Speaking prompts that
    /// are heard (they have a script; a pilot prompt has a shipped recording, a pack prompt has none until a
    /// person listens to a clip and approves it).</summary>
    private List<AudioAsset> Assets()
    {
        var bank = _banks.Bank;
        var assets = new List<AudioAsset>();
        foreach (var stimulus in bank.LsnStimuli)
        {
            bank.MediaManifest.TryGetValue(stimulus.StimulusId, out var media);
            assets.Add(new AudioAsset(
                stimulus.StimulusId,
                "listening",
                stimulus.Band,
                stimulus.Script,
                Math.Max(1, stimulus.SpeakerCount),
                media?.DurationSec,
                !bank.ExcludedStimuli.Contains(stimulus.StimulusId),
                stimulus.PackId));
        }
        foreach (var task in bank.SpeakingTasks)
        {
            var script = !string.IsNullOrWhiteSpace(task.AudioScript) ? task.AudioScript : task.InterlocutorLine;
            var shipped = bank.Mp3PathFor(task.TaskId) != null;
            if (string.IsNullOrWhiteSpace(script) || (!shipped && task.PackId == null))
            {
                continue;
            }
            bank.MediaManifest.TryGetValue(task.TaskId, out var media);
            assets.Add(new AudioAsset(task.TaskId, "speaking_prompt", task.Route, script, 1, media?.DurationSec, shipped, task.PackId));
        }
        return assets;
    }

    private static object ToDto(PlacementAudioVariant v) => new
    {
        variant_id = v.VariantId,
        asset_id = v.AssetId,
        accent = v.Accent,
        label = v.Label,
        voices = v.Voices,
        content_type = v.ContentType,
        duration_sec = v.DurationSec,
        size_bytes = v.SizeBytes,
        status = v.Status,
        // True only for a clip a person listened to and approved. A retired bulk approval stays listed
        // (status approved) but does not serve, so the admin can listen to it and approve it properly.
        listened = PlacementAudioCatalog.ServesCandidates(v),
        created_at = v.CreatedAt,
        created_by = v.CreatedBy,
        reviewed_at = v.ReviewedAt,
        reviewed_by = v.ReviewedBy,
        // Generation record and the automatic checks the reviewer reads before approving (null on older clips).
        model_id = v.ModelId,
        output_format = v.OutputFormat,
        sample_rate_hz = v.SampleRateHz,
        sha256 = v.Sha256,
        quality = v.Quality,
    };

    /// <summary>Every recording with its variants, plus the accent coverage and whether the voice provider
    /// is configured.</summary>
    public async Task<object> ListAsync(CancellationToken ct)
    {
        var options = await _options.GetAsync(ct);
        var variants = _catalog.Snapshot();
        var assets = Assets()
            .Select(a => new
            {
                asset_id = a.AssetId,
                kind = a.Kind,
                band = a.Band,
                speakers = a.Speakers,
                script = a.Script,
                original_duration_sec = a.OriginalDurationSec,
                pack_id = a.PackId,
                shipped_audio = a.ShippedAudio,
                // Served to candidates: it has a healthy shipped recording or a clip a person listened to
                // and approved. An approval made without listening does not count.
                playable = a.ShippedAudio || _catalog.HasApproved(a.AssetId),
                variants = variants
                    .Where(v => string.Equals(v.AssetId, a.AssetId, StringComparison.Ordinal))
                    .OrderBy(v => v.CreatedAt, StringComparer.Ordinal)
                    .Select(ToDto)
                    .ToList(),
            })
            .ToList();

        var accents = variants
            .Where(v => PlacementAudioCatalog.ServesCandidates(v))
            .GroupBy(v => v.Accent, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { accent = g.Key, variants = g.Count(), assets = g.Select(v => v.AssetId).Distinct(StringComparer.Ordinal).Count() })
            .ToList();

        return new
        {
            generated_at = Now(),
            provider = "elevenlabs",
            configured = !string.IsNullOrWhiteSpace(options.ElevenLabsApiKey),
            // What the bulk "make every clip" run would work on, and whether it also replaces shipped recordings.
            bulk_targets = Assets().Count(IsBulkTarget),
            bulk_includes_shipped = BulkIncludesShipped,
            assets,
            accents,
        };
    }

    /// <summary>The voices the provider offers (id, name, labels such as accent and gender), so an admin can
    /// choose by accent. Needs the ElevenLabs key set under Admin > Voice design.</summary>
    public async Task<object> ListVoicesAsync(CancellationToken ct)
    {
        var options = await _options.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(options.ElevenLabsApiKey))
        {
            throw ApiException.Conflict("placement_audio_not_configured", "ElevenLabs is not configured. Add its API key under Admin > Voice design first.");
        }

        var client = _httpFactory.CreateClient("ConversationElevenLabsClient");
        var baseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(options.ElevenLabsTtsBaseUrl);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/voices");
        request.Headers.Add("xi-api-key", options.ElevenLabsApiKey);
        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw ApiException.ServiceUnavailable(
                "placement_audio_voices_failed",
                $"ElevenLabs refused the voice list ({(int)response.StatusCode}): {Safe(text, options.ElevenLabsApiKey)}",
                retryable: false);
        }

        var voices = VoiceDesignAdminEndpoints.ParseElevenLabsVoices(text)
            .Select(v => new { voice_id = v.VoiceId, name = v.Name, category = v.Category, preview_url = v.PreviewUrl, labels = v.Labels })
            .ToList();
        return new { voices };
    }

    private static string Safe(string body, string apiKey)
    {
        var redacted = OetLearner.Api.Services.Rulebook.AiProviderConnectionTester.RedactSecrets(body, apiKey) ?? string.Empty;
        return redacted.Length <= 300 ? redacted : redacted.Substring(0, 300);
    }

    /// <summary>Split a script into the turns to voice. "A: ... B: ..." scripts become one turn per speaker
    /// label; anything else is a single turn by speaker A.</summary>
    internal static List<(int Speaker, string Text)> SplitSegments(string script)
    {
        var result = new List<(int Speaker, string Text)>();
        var text = (script ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return result;
        }

        var matches = SpeakerTurn.Matches(text);
        if (matches.Count == 0)
        {
            result.Add((0, Clip(text)));
            return result;
        }
        foreach (Match match in matches)
        {
            var spoken = match.Groups["text"].Value.Trim();
            if (spoken.Length == 0)
            {
                continue;
            }
            result.Add((match.Groups["spk"].Value[0] - 'A', Clip(spoken)));
        }
        return result;
    }

    private static string Clip(string text) => text.Length <= MaxSegmentChars ? text : text.Substring(0, MaxSegmentChars);

    /// <summary>A mono 16-bit PCM WAV around the samples.</summary>
    internal static byte[] BuildWav(byte[] pcm, int sampleRate)
    {
        using var memory = new MemoryStream(44 + pcm.Length);
        using (var writer = new BinaryWriter(memory, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + pcm.Length);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(pcm.Length);
            writer.Write(pcm);
        }
        return memory.ToArray();
    }

    /// <summary>The recording formats the studio may request, best first. The admin setting "recording quality"
    /// picks the first one; a request the account refuses for its plan steps down to the next one, so a refused
    /// format never fails a whole run. Every format is raw 16-bit mono PCM, which is what the WAV wrapper needs.</summary>
    private static IReadOnlyList<(string Format, int Rate)> FormatChain() =>
        string.Equals(Tunables.PlacementStudioOutputFormat.Value, "pcm_44100", StringComparison.OrdinalIgnoreCase)
            ? new (string Format, int Rate)[] { ("pcm_44100", 44_100), ("pcm_24000", 24_000) }
            : new (string Format, int Rate)[] { ("pcm_24000", 24_000) };

    /// <summary>The voice model for a new clip: the admin's choice under Audio studio settings, else the model
    /// saved under Admin &gt; Voice design, else the built-in eleven_multilingual_v2. A value that is not a plain
    /// model id is ignored.</summary>
    private static string ResolveModel(ConversationOptions options)
    {
        var chosen = (Tunables.PlacementStudioModelId.Value ?? string.Empty).Trim();
        if (chosen.Length is > 0 and <= 64 && chosen.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
        {
            return chosen;
        }
        return string.IsNullOrWhiteSpace(options.ElevenLabsModel) ? "eleven_multilingual_v2" : options.ElevenLabsModel;
    }

    /// <summary>One line of speech from the voice provider as raw 16-bit mono PCM. Returns null, and only when
    /// <paramref name="canStepDown"/> is set, when the provider refuses the requested output format for this
    /// account's plan so the caller can try the next format; every other refusal throws.</summary>
    private async Task<byte[]?> SynthesizePcmAsync(
        ConversationOptions options, string model, string outputFormat, string voice, string text, bool canStepDown, CancellationToken ct)
    {
        var baseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(options.ElevenLabsTtsBaseUrl);
        var url = $"{baseUrl}/text-to-speech/{Uri.EscapeDataString(voice)}?output_format={Uri.EscapeDataString(outputFormat)}";
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["text"] = text,
            ["model_id"] = model,
            ["voice_settings"] = new
            {
                stability = options.ElevenLabsStability,
                similarity_boost = options.ElevenLabsSimilarityBoost,
                style = options.ElevenLabsStyle,
                use_speaker_boost = options.ElevenLabsUseSpeakerBoost,
            },
        });

        var client = _httpFactory.CreateClient("ConversationElevenLabsClient");
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("xi-api-key", options.ElevenLabsApiKey);
        request.Headers.Add("Accept", "audio/pcm");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            var status = (int)response.StatusCode;
            // A plan that does not allow the requested output format answers 4xx and names the format: the caller
            // steps down to the next format. Any other refusal (a bad voice, no credit, a rate limit) is a real failure.
            if (canStepDown && (status is 400 or 402 or 403 or 422) && body.Contains("format", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Placement audio: the account refused output format {Format} (status {Status}).", outputFormat, status);
                return null;
            }
            _logger.LogWarning("Placement audio synthesis refused: status {Status}", status);
            throw ApiException.ServiceUnavailable(
                "placement_audio_generation_failed",
                $"ElevenLabs refused the request ({status}): {Safe(body, options.ElevenLabsApiKey)}",
                retryable: false);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length < 1000)
        {
            throw ApiException.ServiceUnavailable(
                "placement_audio_generation_failed", "ElevenLabs returned almost no audio for a line.", retryable: false);
        }
        return bytes;
    }

    private static string NormalizeAccent(string? accent)
    {
        var cleanAccent = (accent ?? string.Empty).Trim();
        if (cleanAccent.Length < 2 || cleanAccent.Length > 40 || !cleanAccent.All(c => char.IsLetter(c) || c == ' ' || c == '-'))
        {
            throw ApiException.Validation(
                "placement_audio_accent_invalid", "Give the accent as a short plain label, for example British, Australian or Indian.");
        }
        return cleanAccent;
    }

    private static List<string> NormalizeVoices(IReadOnlyList<string>? voiceIds)
    {
        var voices = (voiceIds ?? Array.Empty<string>())
            .Select(v => (v ?? string.Empty).Trim())
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (voices.Count < 1 || voices.Count > 4 || voices.Any(v => v.Length > 64 || !v.All(char.IsAsciiLetterOrDigit)))
        {
            throw ApiException.Validation("placement_audio_voice_invalid", "Choose one voice for each speaker (at most four).");
        }
        return voices;
    }

    private async Task<ConversationOptions> RequireOptionsAsync(CancellationToken ct)
    {
        var options = await _options.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(options.ElevenLabsApiKey))
        {
            throw ApiException.Conflict("placement_audio_not_configured", "ElevenLabs is not configured. Add its API key under Admin > Voice design first.");
        }
        return options;
    }

    /// <summary>Make a new PENDING variant of an asset's script in the chosen accent and voices. Approval is a
    /// separate step (<see cref="SetStatusAsync"/>, or the bulk run below).</summary>
    public async Task<PlacementAudioVariant> GenerateAsync(
        string assetId,
        string accent,
        IReadOnlyList<string> voiceIds,
        string? label,
        PlacementActor actor,
        CancellationToken ct)
    {
        var cleanAccent = NormalizeAccent(accent);
        var voices = NormalizeVoices(voiceIds);
        var cleanLabel = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        if (cleanLabel is { Length: > 80 })
        {
            throw ApiException.Validation("placement_audio_label_too_long", "The label must be 80 characters or fewer.");
        }

        var asset = Assets().FirstOrDefault(a => string.Equals(a.AssetId, assetId, StringComparison.Ordinal))
            ?? throw ApiException.NotFound("placement_audio_asset_not_found", "That recording does not exist.");

        var options = await RequireOptionsAsync(ct);
        return await MakeVariantAsync(asset, cleanAccent, voices, cleanLabel, options, actor, ct);
    }

    private async Task<PlacementAudioVariant> MakeVariantAsync(
        AudioAsset asset,
        string cleanAccent,
        List<string> voices,
        string? cleanLabel,
        ConversationOptions options,
        PlacementActor actor,
        CancellationToken ct)
    {
        var assetId = asset.AssetId;
        var segments = SplitSegments(asset.Script);
        if (segments.Count == 0 || segments.Count > MaxSegments)
        {
            throw ApiException.Validation("placement_audio_script_invalid", "That script cannot be voiced (it is empty or has too many turns).");
        }

        // Every line is requested in the best recording format the plan allows. Only the FIRST line may step the
        // format down (a refused format is a property of the account, not of one line); every later line then uses
        // the format the first one proved, so all lines of one clip share one sample rate.
        var model = ResolveModel(options);
        var chain = FormatChain();
        var chainIndex = 0;
        var lines = new List<byte[]>(segments.Count);
        for (var i = 0; i < segments.Count; i++)
        {
            var voice = voices[Math.Min(segments[i].Speaker, voices.Count - 1)];
            byte[]? audio = null;
            while (audio == null)
            {
                var canStepDown = i == 0 && chainIndex < chain.Count - 1;
                audio = await SynthesizePcmAsync(options, model, chain[chainIndex].Format, voice, segments[i].Text, canStepDown, ct);
                if (audio == null)
                {
                    chainIndex++;
                }
            }
            lines.Add(audio);
        }

        var outputFormat = chain[chainIndex].Format;
        var rate = chain[chainIndex].Rate;
        using var pcm = new MemoryStream();
        var gap = new byte[rate * GapMs / 1000 * 2];
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                pcm.Write(gap, 0, gap.Length);
            }
            // 16-bit samples: an odd trailing byte would shift every later line by one byte.
            pcm.Write(lines[i], 0, lines[i].Length & ~1);
        }
        // The provider's audio stops on the last sound: a short silence keeps a player from clipping the final word.
        var tail = new byte[rate * TailMs / 1000 * 2];
        pcm.Write(tail, 0, tail.Length);

        var samples = pcm.ToArray();

        // Objective checks for the reviewer (warnings only; a person still listens to the whole clip). A fault in the
        // checks never stops a clip being made: it is stored without them and the card says so.
        PlacementAudioQuality? quality = null;
        try
        {
            var words = segments.Sum(s => PlacementAudioQualityGate.CountWords(s.Text));
            var levels = lines.Select(l => PlacementAudioQualityGate.SpeechLevelDbfs(l, rate)).ToList();
            quality = PlacementAudioQualityGate.Analyse(samples, 0, samples.Length, rate, words, levels, Now(), "generation");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Placement audio quality checks failed for {AssetId}; the clip is stored without them.", assetId);
        }

        var wav = BuildWav(samples, rate);
        var variantId = Guid.NewGuid().ToString("N").Substring(0, 12);
        var key = $"placement/audio-variants/{assetId}/{variantId}.wav";
        using (var body = new MemoryStream(wav))
        {
            await _storage.WriteAsync(key, body, ct);
        }

        var variant = new PlacementAudioVariant
        {
            VariantId = variantId,
            AssetId = assetId,
            Accent = cleanAccent,
            Label = cleanLabel,
            Voices = voices,
            StorageKey = key,
            ContentType = "audio/wav",
            Extension = "wav",
            DurationSec = Math.Round((double)samples.Length / (rate * 2), 2),
            SizeBytes = wav.Length,
            Status = PlacementAudioStatus.Pending,
            CreatedAt = Now(),
            CreatedBy = actor.Name ?? actor.Id,
            Sha256 = Hex(SHA256.HashData(wav)),
            ScriptSha256 = Hex(SHA256.HashData(Encoding.UTF8.GetBytes(asset.Script))),
            ModelId = model,
            OutputFormat = outputFormat,
            SampleRateHz = rate,
            VoiceSettings = new PlacementAudioVoiceSettings
            {
                Stability = options.ElevenLabsStability,
                SimilarityBoost = options.ElevenLabsSimilarityBoost,
                Style = options.ElevenLabsStyle,
                UseSpeakerBoost = options.ElevenLabsUseSpeakerBoost,
            },
            GenerationCalls = segments.Count,
            Quality = quality,
        };
        await _catalog.MutateAsync(list =>
        {
            list.Add(variant);
            return 0;
        }, ct);

        _logger.LogInformation(
            "Placement audio variant {VariantId} made for {AssetId} ({Accent}, {Seconds}s, {Format}, {Flags} warning(s)).",
            variantId, assetId, cleanAccent, variant.DurationSec, outputFormat, quality?.Flags.Count ?? 0);
        return variant;
    }

    private static string Hex(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();

    /// <summary>Recordings per bulk request: a request must finish well inside the gateway timeout.</summary>
    public static int MaxBulkBatch => OetLearner.Api.Services.TunableConfig.Tunables.PlacementStudioMaxBulkBatch.Value;

    /// <summary>Admin setting: the bulk run also makes clips for recordings that already ship a recording (the
    /// "replace all audio" run). Off by default.</summary>
    private static bool BulkIncludesShipped => Tunables.PlacementStudioBulkIncludeShipped.Value;

    /// <summary>A recording the bulk run makes a clip for: one with no clip a person listened to and approved, and
    /// either no playable audio at all or the admin switched the "replace shipped recordings too" setting on.</summary>
    private bool IsBulkTarget(AudioAsset asset) =>
        (!asset.ShippedAudio || BulkIncludesShipped) && !_catalog.HasApproved(asset.AssetId);

    /// <summary>One step of "make every missing clip" (the owner's one-click path): for the recordings that have no
    /// playable audio (a pack recording or Speaking prompt ships none), make a clip in the given accent and
    /// voices. Several voice sets are used round-robin so one run gives accent variety. The caller repeats the
    /// call until nothing remains, so a run can be resumed and each request stays short. Making is all this does:
    /// every clip then waits for a person to listen to it and approve it (owner directive 2026-10-24 - a clip
    /// nobody listened to is never approved, and never serves).</summary>
    public async Task<object> GenerateBatchAsync(
        IReadOnlyList<(string? Accent, IReadOnlyList<string>? VoiceIds)> sets,
        int batchSize,
        PlacementActor actor,
        CancellationToken ct)
    {
        if (sets == null || sets.Count < 1 || sets.Count > 3)
        {
            throw ApiException.Validation("placement_audio_bulk_sets_invalid", "Give one to three voice sets (an accent and a voice for each speaker).");
        }
        var cleanSets = sets.Select(s => (Accent: NormalizeAccent(s.Accent), Voices: NormalizeVoices(s.VoiceIds))).ToList();

        var options = await RequireOptionsAsync(ct);
        var variants = _catalog.Snapshot();
        var targets = Assets()
            .Where(IsBulkTarget)
            .OrderBy(a => a.AssetId, StringComparer.Ordinal)
            .ToList();
        PlacementAudioVariant? NewestPending(string assetId) => variants
            .Where(v => string.Equals(v.AssetId, assetId, StringComparison.Ordinal)
                && string.Equals(v.Status, PlacementAudioStatus.Pending, StringComparison.Ordinal))
            .OrderByDescending(v => v.CreatedAt, StringComparer.Ordinal)
            .FirstOrDefault();
        // A recording that already has a pending clip is waiting for review, not for another clip.
        var work = targets.Where(a => NewestPending(a.AssetId) == null).ToList();

        var processed = new List<string>();
        foreach (var asset in work.Take(Math.Clamp(batchSize, 1, MaxBulkBatch)))
        {
            ct.ThrowIfCancellationRequested();
            var set = cleanSets[targets.IndexOf(asset) % cleanSets.Count];
            await MakeVariantAsync(asset, set.Accent, set.Voices, "Bulk run", options, actor, ct);
            processed.Add(asset.AssetId);
        }

        return new
        {
            processed,
            remaining = work.Count - processed.Count,
            total = targets.Count,
        };
    }

    /// <summary>Approve, reject or return to pending. Approval needs the reviewer to confirm that they
    /// listened to the whole clip; only that approval serves a candidate (owner directive 2026-10-24).</summary>
    public async Task<PlacementAudioVariant> SetStatusAsync(
        string variantId,
        string status,
        bool listened,
        PlacementActor actor,
        CancellationToken ct)
    {
        if (!PlacementAudioStatus.IsValid(status))
        {
            throw ApiException.Validation("placement_audio_status_invalid", "Status must be pending, approved or rejected.");
        }
        if (string.Equals(status, PlacementAudioStatus.Approved, StringComparison.Ordinal) && !listened)
        {
            throw ApiException.Validation("placement_audio_listen_required", "Listen to the whole clip before approving it.");
        }

        return await _catalog.MutateAsync(list =>
        {
            var variant = list.FirstOrDefault(v => string.Equals(v.VariantId, variantId, StringComparison.Ordinal))
                ?? throw ApiException.NotFound("placement_audio_variant_not_found", "That variant does not exist.");
            variant.Status = status;
            // The confirmation is the approval. Returning a clip to pending (or rejecting it) clears it, so a
            // later approval needs the reviewer's confirmation again.
            variant.Listened = string.Equals(status, PlacementAudioStatus.Approved, StringComparison.Ordinal);
            variant.ReviewedAt = Now();
            variant.ReviewedBy = actor.Name ?? actor.Id;
            return variant;
        }, ct);
    }

    /// <summary>The audio of a variant for the admin player (any status).</summary>
    public async Task<(byte[] Bytes, string ContentType)> ReadVariantAsync(string variantId, CancellationToken ct)
    {
        var found = await _catalog.ReadAsync(variantId, null, false, ct);
        if (found == null)
        {
            throw ApiException.NotFound("placement_audio_variant_not_found", "That variant or its audio does not exist.");
        }
        return found.Value;
    }

    // ── Audio manifest (Free Placement Test specification of 1 Dec 2026, L-01 required evidence) ─────────────────────

    /// <summary>Voice names by id from the provider's voice list, for the manifest. Best effort: any failure returns
    /// null and the manifest simply lists the ids. A read of the voice list, never a generation.</summary>
    private async Task<Dictionary<string, string>?> TryVoiceNamesAsync(ConversationOptions options, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.ElevenLabsApiKey))
        {
            return null;
        }
        try
        {
            var client = _httpFactory.CreateClient("ConversationElevenLabsClient");
            var baseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(options.ElevenLabsTtsBaseUrl);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/voices");
            request.Headers.Add("xi-api-key", options.ElevenLabsApiKey);
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var text = await response.Content.ReadAsStringAsync(ct);
            return VoiceDesignAdminEndpoints.ParseElevenLabsVoices(text)
                .GroupBy(v => v.VoiceId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Placement audio manifest: the voice names could not be read; ids are listed instead.");
            return null;
        }
    }

    /// <summary>The inventory of every heard recording: the shipped file, every clip made for it and its review state,
    /// which clips an attempt can hear (and in which order delivery indexes them), whether the recording is served,
    /// and the generation record and automatic checks of each clip. Admin click only; it reads the index and the stored
    /// files and calls no generation. With <paramref name="verifyFiles"/> each stored file is read again to prove its
    /// size and SHA-256 and to measure clips made before the automatic checks existed. <c>rows</c> is the same
    /// inventory as one flat row per file, ready for a spreadsheet.</summary>
    public async Task<object> BuildManifestAsync(bool verifyFiles, bool resolveVoiceNames, CancellationToken ct)
    {
        var options = await _options.GetAsync(ct);
        var bank = _banks.Bank;
        var variants = _catalog.Snapshot();
        var assets = Assets().OrderBy(a => a.AssetId, StringComparer.Ordinal).ToList();
        var knownAssetIds = assets.Select(a => a.AssetId).ToHashSet(StringComparer.Ordinal);
        var now = Now();
        var voiceNames = resolveVoiceNames ? await TryVoiceNamesAsync(options, ct) : null;
        var chain = FormatChain();

        var units = new List<object>();
        var rows = new List<object>();
        long shippedBytes = 0;
        long clipBytes = 0;
        var callsRecorded = 0;
        var callsEstimated = 0;
        var servedCount = 0;
        var servedByClip = 0;

        foreach (var asset in assets)
        {
            ct.ThrowIfCancellationRequested();
            var segments = SplitSegments(asset.Script);
            var words = segments.Sum(s => PlacementAudioQualityGate.CountWords(s.Text));
            var scriptSha = Hex(SHA256.HashData(Encoding.UTF8.GetBytes(asset.Script)));
            var assetVariants = variants
                .Where(v => string.Equals(v.AssetId, asset.AssetId, StringComparison.Ordinal))
                .OrderBy(v => v.CreatedAt, StringComparer.Ordinal)
                .ToList();
            // The exact list delivery indexes: an attempt hears pool[hash(attempt, recording) % pool.Count], and the
            // shipped recording only when the pool is empty.
            var pool = PlacementAudioCatalog.ServingPool(variants, asset.AssetId);
            var served = asset.ShippedAudio || pool.Count > 0;
            if (served) servedCount++;
            if (pool.Count > 0) servedByClip++;
            var source = pool.Count > 0 ? "approved_clip" : asset.ShippedAudio ? "shipped_recording" : "none";
            var band = asset.Band;

            object? shipped = null;
            var shippedPath = bank.Mp3PathFor(asset.AssetId);
            if (shippedPath != null)
            {
                var size = new FileInfo(shippedPath).Length;
                shippedBytes += size;
                string? shippedSha = null;
                if (verifyFiles)
                {
                    await using var stream = File.OpenRead(shippedPath);
                    shippedSha = Hex(await SHA256.HashDataAsync(stream, ct));
                }
                shipped = new
                {
                    version = "v1",
                    file_name = asset.AssetId + ".mp3",
                    content_type = "audio/mpeg",
                    size_bytes = size,
                    duration_sec = asset.OriginalDurationSec,
                    sha256 = shippedSha,
                    healthy = asset.ShippedAudio,
                };
                rows.Add(new
                {
                    asset_id = asset.AssetId,
                    kind = asset.Kind,
                    band_or_route = band,
                    pack_id = asset.PackId,
                    speakers = asset.Speakers,
                    script_words = words,
                    script_sha256 = scriptSha,
                    currently_served = served,
                    serving_source = source,
                    serving_pool_size = pool.Count,
                    item = "shipped_recording",
                    version = "v1",
                    file_name = asset.AssetId + ".mp3",
                    status = asset.ShippedAudio ? "healthy" : "unhealthy",
                    serves_candidates = asset.ShippedAudio && pool.Count == 0,
                    listened_confirmation = (bool?)null,
                    accent = (string?)null,
                    voices = (string?)null,
                    model_id = (string?)null,
                    output_format = "mp3",
                    sample_rate_hz = (int?)null,
                    size_bytes = (long?)size,
                    duration_sec = asset.OriginalDurationSec,
                    sha256 = shippedSha,
                    reviewed_by = (string?)null,
                    reviewed_at = (string?)null,
                    created_at = (string?)null,
                    created_by = (string?)null,
                    quality_warnings = (string?)null,
                });
            }

            var variantRows = new List<object>();
            foreach (var v in assetVariants)
            {
                var quality = v.Quality;
                long? sizeOnDisk = null;
                string? recomputed = null;
                bool? matches = null;
                bool? present = null;
                if (verifyFiles)
                {
                    var file = await _catalog.ReadAsync(v.VariantId, v.AssetId, false, ct);
                    present = file != null;
                    if (file != null)
                    {
                        var bytes = file.Value.Bytes;
                        sizeOnDisk = bytes.Length;
                        recomputed = Hex(SHA256.HashData(bytes));
                        if (!string.IsNullOrEmpty(v.Sha256))
                        {
                            matches = string.Equals(v.Sha256, recomputed, StringComparison.Ordinal);
                        }
                        quality ??= PlacementAudioQualityGate.AnalyseWav(bytes, words, now);
                    }
                }

                clipBytes += v.SizeBytes;
                if (v.GenerationCalls is int calls) callsRecorded += calls;
                else callsEstimated += segments.Count;

                var position = pool.IndexOf(v);
                var names = v.Voices.Select(id => voiceNames != null && voiceNames.TryGetValue(id, out var name) ? name : null).ToList();
                var fileName = PlacementAudioCatalog.FileNameOf(v);
                var servesCandidates = PlacementAudioCatalog.ServesCandidates(v);
                var flagCodes = quality == null ? null : string.Join(";", quality.Flags.Select(f => f.Code));

                variantRows.Add(new
                {
                    variant_id = v.VariantId,
                    version = "variant:" + v.VariantId,
                    file_name = fileName,
                    status = v.Status,
                    serves_candidates = servesCandidates,
                    position_in_serving_pool = position >= 0 ? (int?)position : null,
                    listened_confirmation = v.Listened,
                    accent = v.Accent,
                    label = v.Label,
                    voices = v.Voices,
                    voice_names = names,
                    model_id = v.ModelId,
                    output_format = v.OutputFormat,
                    sample_rate_hz = v.SampleRateHz,
                    voice_settings = v.VoiceSettings,
                    generation_calls = v.GenerationCalls,
                    older_clip_without_generation_record = v.ModelId == null,
                    content_type = v.ContentType,
                    size_bytes = v.SizeBytes,
                    size_on_storage_bytes = sizeOnDisk,
                    duration_sec = v.DurationSec,
                    sha256 = v.Sha256,
                    sha256_recomputed = recomputed,
                    sha256_matches = matches,
                    file_present = present,
                    created_at = v.CreatedAt,
                    created_by = v.CreatedBy,
                    reviewed_at = v.ReviewedAt,
                    reviewed_by = v.ReviewedBy,
                    quality,
                });

                rows.Add(new
                {
                    asset_id = asset.AssetId,
                    kind = asset.Kind,
                    band_or_route = band,
                    pack_id = asset.PackId,
                    speakers = asset.Speakers,
                    script_words = words,
                    script_sha256 = scriptSha,
                    currently_served = served,
                    serving_source = source,
                    serving_pool_size = pool.Count,
                    item = "generated_clip",
                    version = "variant:" + v.VariantId,
                    file_name = fileName,
                    status = v.Status,
                    serves_candidates = servesCandidates,
                    listened_confirmation = v.Listened,
                    accent = (string?)v.Accent,
                    voices = (string?)string.Join(";", v.Voices),
                    model_id = v.ModelId,
                    output_format = v.OutputFormat,
                    sample_rate_hz = v.SampleRateHz,
                    size_bytes = (long?)v.SizeBytes,
                    duration_sec = (double?)v.DurationSec,
                    sha256 = v.Sha256 ?? recomputed,
                    reviewed_by = v.ReviewedBy,
                    reviewed_at = v.ReviewedAt,
                    created_at = (string?)v.CreatedAt,
                    created_by = v.CreatedBy,
                    quality_warnings = flagCodes,
                });
            }

            if (shipped == null && assetVariants.Count == 0)
            {
                rows.Add(new
                {
                    asset_id = asset.AssetId,
                    kind = asset.Kind,
                    band_or_route = band,
                    pack_id = asset.PackId,
                    speakers = asset.Speakers,
                    script_words = words,
                    script_sha256 = scriptSha,
                    currently_served = served,
                    serving_source = source,
                    serving_pool_size = pool.Count,
                    item = "no_audio_yet",
                    version = (string?)null,
                    file_name = (string?)null,
                    status = "unserved",
                    serves_candidates = false,
                    listened_confirmation = (bool?)null,
                    accent = (string?)null,
                    voices = (string?)null,
                    model_id = (string?)null,
                    output_format = (string?)null,
                    sample_rate_hz = (int?)null,
                    size_bytes = (long?)null,
                    duration_sec = (double?)null,
                    sha256 = (string?)null,
                    reviewed_by = (string?)null,
                    reviewed_at = (string?)null,
                    created_at = (string?)null,
                    created_by = (string?)null,
                    quality_warnings = (string?)null,
                });
            }

            units.Add(new
            {
                asset_id = asset.AssetId,
                kind = asset.Kind,
                band_or_route = band,
                pack_id = asset.PackId,
                speakers = asset.Speakers,
                script_words = words,
                script_sha256 = scriptSha,
                original_duration_sec = asset.OriginalDurationSec,
                currently_served = served,
                serving_source = source,
                versions_in_use = pool.Count > 0
                    ? pool.Select(v => v.VariantId).ToList()
                    : asset.ShippedAudio ? new List<string> { "v1" } : new List<string>(),
                serving_pool = pool.Select(PlacementAudioCatalog.FileNameOf).ToList(),
                shipped,
                clips = variantRows,
            });
        }

        // Shipped files no recording of the bank points at: the sound-check tone, and the Writing dictation prompts
        // that the current Writing task selection never serves.
        var otherShipped = new List<object>();
        long otherBytes = 0;
        foreach (var pair in bank.MediaManifest.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (knownAssetIds.Contains(pair.Key)) continue;
            var path = bank.Mp3PathFor(pair.Key);
            long? size = null;
            string? sha = null;
            if (path != null)
            {
                size = new FileInfo(path).Length;
                otherBytes += size.Value;
                if (verifyFiles)
                {
                    await using var stream = File.OpenRead(path);
                    sha = Hex(await SHA256.HashDataAsync(stream, ct));
                }
            }
            var tone = string.Equals(pair.Key, "CALIBRATION-DEMO-TONE", StringComparison.Ordinal);
            otherShipped.Add(new
            {
                asset_id = pair.Key,
                role = tone ? "sound_check_tone" : pair.Key.StartsWith("WRT-", StringComparison.Ordinal) ? "writing_dictation_prompt_not_served" : "not_referenced",
                version = "v1",
                file_name = path == null ? null : tone ? "sample_tone.mp3" : pair.Key + ".mp3",
                served_to_candidates = tone && path != null,
                size_bytes = size,
                duration_sec = pair.Value.DurationSec,
                sha256 = sha,
            });
        }

        var totals = new
        {
            units = assets.Count,
            units_listening = assets.Count(a => a.Kind == "listening"),
            units_speaking_prompt = assets.Count(a => a.Kind == "speaking_prompt"),
            units_served = servedCount,
            units_unserved = assets.Count - servedCount,
            units_serving_approved_clip = servedByClip,
            units_serving_shipped_recording = servedCount - servedByClip,
            clips_total = variants.Count,
            clips_serving = variants.Count(PlacementAudioCatalog.ServesCandidates),
            clips_pending = variants.Count(v => string.Equals(v.Status, PlacementAudioStatus.Pending, StringComparison.Ordinal)),
            clips_rejected = variants.Count(v => string.Equals(v.Status, PlacementAudioStatus.Rejected, StringComparison.Ordinal)),
            clips_approved_without_listening = variants.Count(v =>
                string.Equals(v.Status, PlacementAudioStatus.Approved, StringComparison.Ordinal) && !PlacementAudioCatalog.ServesCandidates(v)),
            clips_with_stored_warnings = variants.Count(v => v.Quality != null && v.Quality.Flags.Count > 0),
            clips_without_stored_checks = variants.Count(v => v.Quality == null),
            clips_without_known_recording = variants.Count(v => !knownAssetIds.Contains(v.AssetId)),
            bytes_shipped_recordings = shippedBytes,
            bytes_other_shipped = otherBytes,
            bytes_clips = clipBytes,
            generation_calls_recorded = callsRecorded,
            generation_calls_estimated_for_older_clips = callsEstimated,
        };

        return new
        {
            generated_at = now,
            verified_files = verifyFiles,
            delivery = new
            {
                candidate_route = "GET /v1/placement/audio/{fileName}",
                source = "stored files only: a shipped recording on disk (v1.mp3) or a stored generated clip a person listened to and approved",
                generation_in_candidate_requests = "none: the studio that calls the voice provider is reachable only from the admin routes under /v1/admin/placement/audio",
                version_rule = "A clip is served as {asset}~{variantId}.wav and its file is never rewritten, so one name is one content. A shipped recording is {asset}.mp3 (version v1).",
                choice_rule = "An attempt hears serving_pool[hash(sessionId|assetId) % pool size], so a reload plays the same clip; the shipped recording only when the pool is empty.",
            },
            generation = new
            {
                provider = "elevenlabs",
                configured = !string.IsNullOrWhiteSpace(options.ElevenLabsApiKey),
                model_id = ResolveModel(options),
                output_format_preference = chain[0].Format,
                output_format_fallbacks = chain.Skip(1).Select(c => c.Format).ToList(),
                voice_settings = new
                {
                    stability = options.ElevenLabsStability,
                    similarity_boost = options.ElevenLabsSimilarityBoost,
                    style = options.ElevenLabsStyle,
                    use_speaker_boost = options.ElevenLabsUseSpeakerBoost,
                },
                pause_between_lines_ms = GapMs,
                note = "These are the settings the NEXT clip would be made with. Each clip records the settings it was actually made with.",
            },
            totals,
            units,
            other_shipped = otherShipped,
            rows,
        };
    }
}

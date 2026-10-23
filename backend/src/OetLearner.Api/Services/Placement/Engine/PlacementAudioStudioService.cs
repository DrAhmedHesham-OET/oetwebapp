using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Configuration;
using OetLearner.Api.Endpoints;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.Conversation.Tts;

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
    private const int SampleRate = 24_000;
    // Admin-panel tunables (owner directive 2026-10-23).
    private static int GapMs => OetLearner.Api.Services.TunableConfig.Tunables.PlacementStudioGapMs.Value;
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
    /// clip is approved).</summary>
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
        created_at = v.CreatedAt,
        created_by = v.CreatedBy,
        reviewed_at = v.ReviewedAt,
        reviewed_by = v.ReviewedBy,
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
                // Served to candidates: it has a healthy shipped recording or an approved accent clip.
                playable = a.ShippedAudio || _catalog.HasApproved(a.AssetId),
                variants = variants
                    .Where(v => string.Equals(v.AssetId, a.AssetId, StringComparison.Ordinal))
                    .OrderBy(v => v.CreatedAt, StringComparer.Ordinal)
                    .Select(ToDto)
                    .ToList(),
            })
            .ToList();

        var accents = variants
            .Where(v => string.Equals(v.Status, PlacementAudioStatus.Approved, StringComparison.Ordinal))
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

    private async Task<byte[]> SynthesizePcmAsync(ConversationOptions options, string voice, string text, CancellationToken ct)
    {
        var model = string.IsNullOrWhiteSpace(options.ElevenLabsModel) ? "eleven_multilingual_v2" : options.ElevenLabsModel;
        var baseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(options.ElevenLabsTtsBaseUrl);
        var url = $"{baseUrl}/text-to-speech/{Uri.EscapeDataString(voice)}?output_format=pcm_{SampleRate.ToString(CultureInfo.InvariantCulture)}";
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
            _logger.LogWarning("Placement audio synthesis refused: status {Status}", (int)response.StatusCode);
            throw ApiException.ServiceUnavailable(
                "placement_audio_generation_failed",
                $"ElevenLabs refused the request ({(int)response.StatusCode}): {Safe(body, options.ElevenLabsApiKey)}",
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

        using var pcm = new MemoryStream();
        var gap = new byte[SampleRate * 2 * GapMs / 1000];
        for (var i = 0; i < segments.Count; i++)
        {
            var voice = voices[Math.Min(segments[i].Speaker, voices.Count - 1)];
            var audio = await SynthesizePcmAsync(options, voice, segments[i].Text, ct);
            if (i > 0)
            {
                pcm.Write(gap, 0, gap.Length);
            }
            pcm.Write(audio, 0, audio.Length);
        }

        var samples = pcm.ToArray();
        var wav = BuildWav(samples, SampleRate);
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
            DurationSec = Math.Round((double)samples.Length / (SampleRate * 2), 2),
            SizeBytes = wav.Length,
            Status = PlacementAudioStatus.Pending,
            CreatedAt = Now(),
            CreatedBy = actor.Name ?? actor.Id,
        };
        await _catalog.MutateAsync(list =>
        {
            list.Add(variant);
            return 0;
        }, ct);

        _logger.LogInformation(
            "Placement audio variant {VariantId} made for {AssetId} ({Accent}, {Seconds}s).",
            variantId, assetId, cleanAccent, variant.DurationSec);
        return variant;
    }

    /// <summary>Recordings per bulk request: a request must finish well inside the gateway timeout.</summary>
    public static int MaxBulkBatch => OetLearner.Api.Services.TunableConfig.Tunables.PlacementStudioMaxBulkBatch.Value;

    /// <summary>One step of "make every missing clip" (the owner's one-click path): for the recordings that have no
    /// playable audio (a pack recording or Speaking prompt ships none), make a clip in the given accent and voices
    /// and, when asked, approve it. Several voice sets are used round-robin so one run gives accent variety. The
    /// caller repeats the call until nothing remains, so a run can be resumed and each request stays short.
    /// Approving without listening to each clip needs the admin's explicit acknowledgement; the endpoint audits it.</summary>
    public async Task<object> GenerateBatchAsync(
        IReadOnlyList<(string? Accent, IReadOnlyList<string>? VoiceIds)> sets,
        bool approve,
        bool acceptWithoutListening,
        int batchSize,
        PlacementActor actor,
        CancellationToken ct)
    {
        if (sets == null || sets.Count < 1 || sets.Count > 3)
        {
            throw ApiException.Validation("placement_audio_bulk_sets_invalid", "Give one to three voice sets (an accent and a voice for each speaker).");
        }
        var cleanSets = sets.Select(s => (Accent: NormalizeAccent(s.Accent), Voices: NormalizeVoices(s.VoiceIds))).ToList();
        if (approve && !acceptWithoutListening)
        {
            throw ApiException.Validation(
                "placement_audio_bulk_ack_required",
                "Approving every clip at once needs your confirmation that you accept clips you have not each listened to.");
        }

        var options = await RequireOptionsAsync(ct);
        var variants = _catalog.Snapshot();
        var targets = Assets()
            .Where(a => !a.ShippedAudio && !_catalog.HasApproved(a.AssetId))
            .OrderBy(a => a.AssetId, StringComparer.Ordinal)
            .ToList();
        PlacementAudioVariant? NewestPending(string assetId) => variants
            .Where(v => string.Equals(v.AssetId, assetId, StringComparison.Ordinal)
                && string.Equals(v.Status, PlacementAudioStatus.Pending, StringComparison.Ordinal))
            .OrderByDescending(v => v.CreatedAt, StringComparer.Ordinal)
            .FirstOrDefault();
        // Making clips only: a recording that already has a pending clip is waiting for review, not for another clip.
        var work = approve ? targets : targets.Where(a => NewestPending(a.AssetId) == null).ToList();

        var processed = new List<string>();
        foreach (var asset in work.Take(Math.Clamp(batchSize, 1, MaxBulkBatch)))
        {
            ct.ThrowIfCancellationRequested();
            var variant = approve ? NewestPending(asset.AssetId) : null;
            if (variant == null)
            {
                var set = cleanSets[targets.IndexOf(asset) % cleanSets.Count];
                variant = await MakeVariantAsync(
                    asset, set.Accent, set.Voices, approve ? "Bulk run, approved without listening" : "Bulk run", options, actor, ct);
            }
            if (approve)
            {
                var variantId = variant.VariantId;
                await _catalog.MutateAsync(list =>
                {
                    var found = list.First(v => string.Equals(v.VariantId, variantId, StringComparison.Ordinal));
                    found.Status = PlacementAudioStatus.Approved;
                    found.ReviewedAt = Now();
                    found.ReviewedBy = actor.Name ?? actor.Id;
                    if (string.IsNullOrEmpty(found.Label))
                    {
                        found.Label = "Approved in bulk without listening";
                    }
                    return 0;
                }, ct);
            }
            processed.Add(asset.AssetId);
        }

        return new
        {
            processed,
            remaining = work.Count - processed.Count,
            total = targets.Count,
            approved = approve,
        };
    }

    /// <summary>Approve, reject or return to pending. Approval needs the reviewer to confirm that they
    /// listened to the whole clip.</summary>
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
}

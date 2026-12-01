using System.Text;
using System.Text.Json.Serialization;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Audio variants (closure specification sections 5 and 12: accent diversity).
//
// The shipped Listening and Speaking-prompt recordings are machine-voiced in one voice. A VARIANT is
// another recording of the SAME script (same words, same questions) in a different, legitimate accent.
// Variants are made on the admin page (Admin > Placement > Listening audio and accents), listened to by a
// person and approved there; only a clip a person listened to AND approved is ever served. An attempt hears
// one such clip of each asset, chosen by a stable hash of the attempt and the asset, so a reload plays the
// same clip. An asset with no approved clip keeps its shipped recording. Scoring is unchanged: it grades
// intelligibility and communication, never an accent.
//
// Variants live in the platform file storage (never in git, never in the database): the audio under
// placement/audio-variants/{asset}/{variant}.wav and a small index with the review state.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Review state of an audio variant.</summary>
public static class PlacementAudioStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    public static bool IsValid(string? value) => value is Pending or Approved or Rejected;
}

public sealed class PlacementAudioVariant
{
    [JsonPropertyName("variant_id")] public string VariantId { get; set; } = string.Empty;
    /// <summary>The Listening stimulus id (LSN-...) or Speaking task id (SPK-...) the recording belongs to.</summary>
    [JsonPropertyName("asset_id")] public string AssetId { get; set; } = string.Empty;
    /// <summary>A short plain label such as "British" or "Indian".</summary>
    [JsonPropertyName("accent")] public string Accent { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string? Label { get; set; }
    /// <summary>The synthetic voice ids used (one per speaker).</summary>
    [JsonPropertyName("voices")] public List<string> Voices { get; set; } = new();
    [JsonPropertyName("storage_key")] public string StorageKey { get; set; } = string.Empty;
    [JsonPropertyName("content_type")] public string ContentType { get; set; } = "audio/wav";
    [JsonPropertyName("extension")] public string Extension { get; set; } = "wav";
    [JsonPropertyName("duration_sec")] public double DurationSec { get; set; }
    [JsonPropertyName("size_bytes")] public long SizeBytes { get; set; }
    /// <summary>pending | approved | rejected.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = PlacementAudioStatus.Pending;
    /// <summary>True only when a person ticked "I listened to the whole clip" and approved it. An approval
    /// recorded without that confirmation (the retired bulk-approve run) never serves a candidate. Null on an
    /// index written before the field existed; <see cref="PlacementAudioCatalog.ServesCandidates"/> reads a
    /// legacy approval as listened only when its label does not say it was approved without listening.</summary>
    [JsonPropertyName("listened")] public bool? Listened { get; set; }
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = string.Empty;
    [JsonPropertyName("created_by")] public string? CreatedBy { get; set; }
    [JsonPropertyName("reviewed_at")] public string? ReviewedAt { get; set; }
    [JsonPropertyName("reviewed_by")] public string? ReviewedBy { get; set; }

    // ── Generation record (specification of 1 Dec 2026, L-01 evidence). Null on a clip made before these fields
    // existed; the manifest then says so instead of guessing. ──
    /// <summary>SHA-256 (hex) of the stored file, written when the clip was made. A clip's file name carries its
    /// variant id and the file is never rewritten, so one name is one content for ever.</summary>
    [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
    /// <summary>SHA-256 (hex) of the approved script text the clip was voiced from.</summary>
    [JsonPropertyName("script_sha256")] public string? ScriptSha256 { get; set; }
    [JsonPropertyName("model_id")] public string? ModelId { get; set; }
    /// <summary>The provider output format that was actually used (for example pcm_24000).</summary>
    [JsonPropertyName("output_format")] public string? OutputFormat { get; set; }
    [JsonPropertyName("sample_rate_hz")] public int? SampleRateHz { get; set; }
    [JsonPropertyName("voice_settings")] public PlacementAudioVoiceSettings? VoiceSettings { get; set; }
    /// <summary>Calls made to the voice provider for this clip (one per voiced line).</summary>
    [JsonPropertyName("generation_calls")] public int? GenerationCalls { get; set; }
    /// <summary>Automatic checks measured when the clip was made; shown to the reviewer before approval.</summary>
    [JsonPropertyName("quality")] public PlacementAudioQuality? Quality { get; set; }
}

/// <summary>The voice settings a clip was made with (the platform's ElevenLabs settings under Admin &gt; Voice design).</summary>
public sealed class PlacementAudioVoiceSettings
{
    [JsonPropertyName("stability")] public double Stability { get; set; }
    [JsonPropertyName("similarity_boost")] public double SimilarityBoost { get; set; }
    [JsonPropertyName("style")] public double Style { get; set; }
    [JsonPropertyName("use_speaker_boost")] public bool UseSpeakerBoost { get; set; }
}

public sealed class PlacementAudioIndex
{
    [JsonPropertyName("variants")] public List<PlacementAudioVariant> Variants { get; set; } = new();
}

/// <summary>The recording one attempt hears for one asset: the file name under /api/media/audio/, its
/// duration, and (for a variant) which one it is.</summary>
public sealed record PlacementAudioChoice(string FileName, double? DurationSec, string? VariantId, string? Accent);

/// <summary>An audio file the learner endpoint serves: a path on disk (the shipped recordings) or the bytes of
/// an approved variant from the platform file storage.</summary>
public sealed record PlacementAudioFile(string? Path, byte[]? Bytes, string ContentType);

public sealed class PlacementAudioCatalog
{
    public const string IndexKey = "placement/audio-variants/index.json";

    private readonly IFileStorage _storage;
    private readonly ILogger<PlacementAudioCatalog> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private volatile IReadOnlyList<PlacementAudioVariant> _variants = Array.Empty<PlacementAudioVariant>();

    public PlacementAudioCatalog(IFileStorage storage, ILogger<PlacementAudioCatalog> logger)
    {
        _storage = storage;
        _logger = logger;
    }

    /// <summary>The variants as last read from storage (every status).</summary>
    public IReadOnlyList<PlacementAudioVariant> Snapshot() => _variants;

    public PlacementAudioVariant? Find(string variantId) =>
        _variants.FirstOrDefault(v => string.Equals(v.VariantId, variantId, StringComparison.Ordinal));

    /// <summary>True when the asset has at least one clip a person listened to and approved. An asset whose
    /// shipped recording is missing or unhealthy (a pack stimulus that has no audio yet) is served once such a
    /// clip is approved.</summary>
    public bool HasApproved(string assetId) =>
        _variants.Any(v => string.Equals(v.AssetId, assetId, StringComparison.Ordinal) && ServesCandidates(v));

    /// <summary>True when this clip may be played to a candidate: approved by a person who listened to it.
    /// An approval the retired bulk run made without listening never serves, even though the row is kept
    /// (and still shows in the admin list) so the mistake stays visible and auditable.</summary>
    public static bool ServesCandidates(PlacementAudioVariant variant)
    {
        if (!string.Equals(variant.Status, PlacementAudioStatus.Approved, StringComparison.Ordinal))
        {
            return false;
        }
        if (variant.Listened is bool listened)
        {
            return listened;
        }
        // Index rows written before `listened` existed: the bulk run labelled its approvals, so anything else
        // was a per-clip approval that already required the reviewer's confirmation.
        return variant.Label?.Contains("without listening", StringComparison.OrdinalIgnoreCase) != true;
    }

    /// <summary>The clips an attempt can hear for an asset (every one a person listened to and approved), in the
    /// order <see cref="Choose"/> indexes them. The admin audio manifest reads the same list, so what it reports is
    /// exactly what delivery uses.</summary>
    public static List<PlacementAudioVariant> ServingPool(IReadOnlyList<PlacementAudioVariant> variants, string assetId) =>
        variants
            .Where(v => string.Equals(v.AssetId, assetId, StringComparison.Ordinal) && ServesCandidates(v))
            .OrderBy(v => v.VariantId, StringComparer.Ordinal)
            .ToList();

    /// <summary>The file name a clip is served under (<c>LSN-B1-S1~3f2a9c01d4be.wav</c>). The variant id is part of the
    /// name and a clip's file is never rewritten, so one file name is one content for ever.</summary>
    public static string FileNameOf(PlacementAudioVariant variant) =>
        variant.AssetId + "~" + variant.VariantId + "." + variant.Extension;

    /// <summary>The recording an attempt hears: one clip a person listened to and approved, chosen by a stable
    /// hash of the attempt and the asset, else the shipped recording. Pure: the same inputs always give the same
    /// clip.</summary>
    public static PlacementAudioChoice Choose(
        IReadOnlyList<PlacementAudioVariant> variants,
        string assetId,
        string sessionId,
        double? originalDurationSec)
    {
        var approved = ServingPool(variants, assetId);
        if (approved.Count == 0)
        {
            return new PlacementAudioChoice(assetId + ".mp3", originalDurationSec, null, null);
        }

        var chosen = approved[(int)(StableHash(sessionId + "|" + assetId) % (uint)approved.Count)];
        return new PlacementAudioChoice(
            FileNameOf(chosen),
            chosen.DurationSec > 0.0 ? chosen.DurationSec : originalDurationSec,
            chosen.VariantId,
            chosen.Accent);
    }

    public PlacementAudioChoice ChooseFor(string assetId, string sessionId, double? originalDurationSec) =>
        Choose(_variants, assetId, sessionId, originalDurationSec);

    /// <summary>FNV-1a over the text: stable across runs and processes (unlike string.GetHashCode).</summary>
    private static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var ch in text)
        {
            hash ^= ch;
            hash *= 16777619u;
        }
        return hash;
    }

    /// <summary>Re-read the index (the other blue/green slot may have changed it).</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        // Under the write lock, so a refresh never opens the index while this process is rewriting it.
        await _writeLock.WaitAsync(ct);
        try
        {
            _variants = await ReadIndexAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<List<PlacementAudioVariant>> ReadIndexAsync(CancellationToken ct)
    {
        if (!await _storage.ExistsAsync(IndexKey, ct))
        {
            return new List<PlacementAudioVariant>();
        }

        await using var stream = await _storage.OpenReadAsync(IndexKey, ct);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        var index = PlacementJson.Deserialize<PlacementAudioIndex>(Encoding.UTF8.GetString(buffer.ToArray()));
        return index?.Variants ?? new List<PlacementAudioVariant>();
    }

    /// <summary>Read-modify-write of the shared index under a lock, re-reading it first so a change made by
    /// the other slot is not overwritten. The mutator may throw to abort without writing.</summary>
    public async Task<T> MutateAsync<T>(Func<List<PlacementAudioVariant>, T> mutate, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            var list = await ReadIndexAsync(ct);
            var result = mutate(list);
            var json = PlacementJson.Serialize(new PlacementAudioIndex { Variants = list });
            using var body = new MemoryStream(Encoding.UTF8.GetBytes(json));
            await _storage.WriteAsync(IndexKey, body, ct);
            _variants = list.ToList();
            _logger.LogInformation("Placement audio index written: {Count} variant(s).", list.Count);
            return result;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>The bytes of a variant, or null when it does not exist, belongs to another asset, does not
    /// serve candidates (when <paramref name="approvedOnly"/>) or its file is gone.</summary>
    public async Task<(byte[] Bytes, string ContentType)?> ReadAsync(
        string variantId,
        string? assetId,
        bool approvedOnly,
        CancellationToken ct)
    {
        var variant = Find(variantId);
        if (variant == null)
        {
            return null;
        }
        if (assetId != null && !string.Equals(variant.AssetId, assetId, StringComparison.Ordinal))
        {
            return null;
        }
        if (approvedOnly && !ServesCandidates(variant))
        {
            return null;
        }
        if (!await _storage.ExistsAsync(variant.StorageKey, ct))
        {
            return null;
        }

        await using var stream = await _storage.OpenReadAsync(variant.StorageKey, ct);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return (buffer.ToArray(), variant.ContentType);
    }
}

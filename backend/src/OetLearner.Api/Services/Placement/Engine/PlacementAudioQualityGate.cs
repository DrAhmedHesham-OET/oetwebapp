using System.Buffers.Binary;
using System.Text.Json.Serialization;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Objective checks of a generated audio clip (Free Placement Test specification of 1 Dec 2026, L-02).
//
// The checks run on the raw PCM the voice provider returned, in managed code only (no ffmpeg, no provider call):
// speaking pace against the script's word count, leading / trailing / internal silence, peak and speech level,
// clipping and the level spread between the lines of a conversation. They are stored with the clip and shown to
// the reviewer BEFORE approval. They are warnings only: a clip is approved by a person who listened to all of it
// (owner directive 2026-10-24), never by these numbers.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>One automatic warning about a clip. The reviewer must read it; it never approves or rejects.</summary>
public sealed class PlacementAudioQualityFlag
{
    [JsonPropertyName("code")] public string Code { get; set; } = string.Empty;
    /// <summary>"warn", or "fail" when the clip is unusable as it stands (for example silent).</summary>
    [JsonPropertyName("severity")] public string Severity { get; set; } = "warn";
    [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
}

/// <summary>What was measured on a clip, and the warnings that follow from it.</summary>
public sealed class PlacementAudioQuality
{
    [JsonPropertyName("checked_at")] public string CheckedAt { get; set; } = string.Empty;
    /// <summary>"generation" (measured when the clip was made) or "recomputed_from_file" (measured again from the stored file).</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "generation";
    [JsonPropertyName("duration_sec")] public double DurationSec { get; set; }
    /// <summary>Words of the script that were voiced.</summary>
    [JsonPropertyName("words")] public int Words { get; set; }
    /// <summary>Words per minute over the part of the clip between the first and the last spoken sound.</summary>
    [JsonPropertyName("words_per_minute")] public double WordsPerMinute { get; set; }
    [JsonPropertyName("leading_silence_ms")] public int LeadingSilenceMs { get; set; }
    [JsonPropertyName("trailing_silence_ms")] public int TrailingSilenceMs { get; set; }
    [JsonPropertyName("longest_pause_ms")] public int LongestPauseMs { get; set; }
    [JsonPropertyName("long_pauses")] public int LongPauses { get; set; }
    [JsonPropertyName("peak_dbfs")] public double PeakDbfs { get; set; }
    /// <summary>Average level of the spoken frames (silence left out), in dB relative to full scale.</summary>
    [JsonPropertyName("speech_level_dbfs")] public double SpeechLevelDbfs { get; set; }
    [JsonPropertyName("clipped_samples")] public int ClippedSamples { get; set; }
    /// <summary>Gap in dB between the loudest and the quietest line; null for a one-line clip or an older clip.</summary>
    [JsonPropertyName("level_spread_db")] public double? LevelSpreadDb { get; set; }
    [JsonPropertyName("flags")] public List<PlacementAudioQualityFlag> Flags { get; set; } = new();
}

public static class PlacementAudioQualityGate
{
    private const int FrameMs = 20;
    // A sample at or above this magnitude (0.99 of full scale) counts as touching the ceiling.
    private const int ClipLevel = 32440;
    private const double Floor = -120.0;

    // Admin-panel tunables (owner directive 2026-10-23), read on every check so a change applies live.
    private static int MinWordsPerMinute => Tunables.PlacementAudioQcMinWpm.Value;
    private static int MaxWordsPerMinute => Tunables.PlacementAudioQcMaxWpm.Value;
    private static int MaxPauseMs => Tunables.PlacementAudioQcMaxPauseMs.Value;
    private static int MaxEdgeSilenceMs => Tunables.PlacementAudioQcMaxEdgeSilenceMs.Value;
    private static int MinEndSilenceMs => Tunables.PlacementAudioQcMinEndSilenceMs.Value;
    private static double SilenceDbfs => Tunables.PlacementAudioQcSilenceDbfs.Value;
    private static double MinSpeechDbfs => Tunables.PlacementAudioQcMinSpeechDbfs.Value;
    private static int MaxClippedSamples => Tunables.PlacementAudioQcMaxClippedSamples.Value;
    private static double MaxLevelSpreadDb => Tunables.PlacementAudioQcMaxLevelSpreadDb.Value;

    private sealed record FrameScan(double[] Power, double[] Db, int Peak, int Clipped);

    /// <summary>Words in a piece of script text (whitespace separated).</summary>
    public static int CountWords(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;

    private static double PowerToDb(double power) =>
        power <= 1e-12 ? Floor : Math.Max(Floor, 10.0 * Math.Log10(power));

    /// <summary>Per 20 ms frame: mean power (relative to full scale squared) and its level in dB; plus the peak
    /// magnitude and the number of samples at the ceiling. The audio is 16-bit little-endian mono PCM.</summary>
    private static FrameScan Scan(byte[] pcm, int offset, int length, int sampleRate)
    {
        var samples = length / 2;
        var frameSamples = Math.Max(1, sampleRate * FrameMs / 1000);
        var frames = (samples + frameSamples - 1) / frameSamples;
        var power = new double[frames];
        var db = new double[frames];
        var span = new ReadOnlySpan<byte>(pcm, offset, samples * 2);
        var peak = 0;
        var clipped = 0;
        for (var f = 0; f < frames; f++)
        {
            var start = f * frameSamples;
            var end = Math.Min(samples, start + frameSamples);
            double sum = 0;
            for (var i = start; i < end; i++)
            {
                int sample = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(i * 2, 2));
                var magnitude = sample < 0 ? -sample : sample;
                if (magnitude > peak) peak = magnitude;
                if (magnitude >= ClipLevel) clipped++;
                sum += (double)sample * sample;
            }
            var count = Math.Max(1, end - start);
            power[f] = sum / count / (32768.0 * 32768.0);
            db[f] = PowerToDb(power[f]);
        }
        return new FrameScan(power, db, peak, clipped);
    }

    /// <summary>Average level of the spoken frames of a clip (silence left out), in dBFS; -120 when nothing is
    /// spoken. Used to compare the lines of one conversation.</summary>
    public static double SpeechLevelDbfs(byte[] pcm, int sampleRate)
    {
        var scan = Scan(pcm, 0, pcm.Length, sampleRate);
        return SpeechLevel(scan, 0, scan.Db.Length - 1);
    }

    private static double SpeechLevel(FrameScan scan, int first, int last)
    {
        var silence = SilenceDbfs;
        double sum = 0;
        var active = 0;
        for (var f = Math.Max(0, first); f <= last && f < scan.Db.Length; f++)
        {
            if (scan.Db[f] < silence) continue;
            sum += scan.Power[f];
            active++;
        }
        return active == 0 ? Floor : Math.Round(PowerToDb(sum / active), 1);
    }

    /// <summary>Measure a clip and decide which warnings the reviewer must read. <paramref name="lineLevelsDbfs"/> is
    /// the speech level of each voiced line (from <see cref="SpeechLevelDbfs"/>), or null when it is not known.</summary>
    public static PlacementAudioQuality Analyse(
        byte[] pcm, int offset, int length, int sampleRate, int words,
        IReadOnlyList<double>? lineLevelsDbfs, string checkedAt, string source)
    {
        var scan = Scan(pcm, offset, length, sampleRate);
        var frames = scan.Db.Length;
        var silence = SilenceDbfs;
        var duration = (length / 2) / (double)Math.Max(1, sampleRate);

        var quality = new PlacementAudioQuality
        {
            CheckedAt = checkedAt,
            Source = source,
            DurationSec = Math.Round(duration, 2),
            Words = words,
            PeakDbfs = Math.Round(PowerToDb(Math.Pow(scan.Peak / 32768.0, 2)), 1),
            ClippedSamples = scan.Clipped,
        };

        var first = -1;
        var last = -1;
        for (var f = 0; f < frames; f++)
        {
            if (scan.Db[f] < silence) continue;
            if (first < 0) first = f;
            last = f;
        }

        if (first < 0)
        {
            quality.LeadingSilenceMs = (int)Math.Round(duration * 1000.0);
            quality.SpeechLevelDbfs = Floor;
            quality.Flags.Add(new PlacementAudioQualityFlag
            {
                Code = "no_speech",
                Severity = "fail",
                Message = "The clip is silent or almost silent. Do not approve it.",
            });
            return quality;
        }

        quality.LeadingSilenceMs = first * FrameMs;
        quality.TrailingSilenceMs = Math.Max(0, (frames - 1 - last) * FrameMs);

        // Silence between the first and the last spoken frame: the pause the studio puts between lines plus whatever
        // silence the provider added. A run of silent frames is closed by the next spoken frame.
        var maxPause = MaxPauseMs;
        var run = 0;
        var longestMs = 0;
        var longPauses = 0;
        for (var f = first; f <= last; f++)
        {
            if (scan.Db[f] < silence)
            {
                run++;
                continue;
            }
            var runMs = run * FrameMs;
            if (runMs > longestMs) longestMs = runMs;
            if (runMs > maxPause) longPauses++;
            run = 0;
        }
        quality.LongestPauseMs = longestMs;
        quality.LongPauses = longPauses;

        quality.SpeechLevelDbfs = SpeechLevel(scan, first, last);

        var activeSeconds = Math.Max(0.5, (last - first + 1) * FrameMs / 1000.0);
        quality.WordsPerMinute = words > 0 ? Math.Round(words / (activeSeconds / 60.0), 0) : 0;

        if (lineLevelsDbfs is { Count: >= 2 })
        {
            var spoken = lineLevelsDbfs.Where(level => level > -100.0).ToList();
            if (spoken.Count >= 2)
            {
                quality.LevelSpreadDb = Math.Round(spoken.Max() - spoken.Min(), 1);
            }
        }

        AddFlags(quality);
        return quality;
    }

    private static void AddFlags(PlacementAudioQuality q)
    {
        void Warn(string code, string message) =>
            q.Flags.Add(new PlacementAudioQualityFlag { Code = code, Severity = "warn", Message = message });

        if (q.Words > 0 && q.WordsPerMinute > MaxWordsPerMinute)
        {
            Warn("too_fast", $"Speech runs at about {q.WordsPerMinute:0} words a minute, faster than the {MaxWordsPerMinute} limit. A learner may not be able to follow it.");
        }
        else if (q.Words > 0 && q.WordsPerMinute < MinWordsPerMinute)
        {
            Warn("too_slow", $"Speech runs at about {q.WordsPerMinute:0} words a minute, slower than the {MinWordsPerMinute} limit. The pacing may sound unnatural.");
        }

        if (q.LongPauses > 0)
        {
            Warn("long_pause", $"{q.LongPauses} pause{(q.LongPauses == 1 ? string.Empty : "s")} longer than {MaxPauseMs / 1000.0:0.0} s inside the clip (the longest is {q.LongestPauseMs / 1000.0:0.0} s).");
        }

        if (q.LeadingSilenceMs > MaxEdgeSilenceMs)
        {
            Warn("leading_silence", $"The clip starts with {q.LeadingSilenceMs / 1000.0:0.0} s of silence.");
        }

        if (q.TrailingSilenceMs > MaxEdgeSilenceMs)
        {
            Warn("trailing_silence", $"The clip ends with {q.TrailingSilenceMs / 1000.0:0.0} s of silence.");
        }
        else if (q.TrailingSilenceMs < MinEndSilenceMs)
        {
            // Only the very last 20 ms frame still holding speech (with the default) means the audio was cut off.
            Warn("abrupt_end", "The clip may end abruptly: there is almost no silence after the last word. Listen to the ending.");
        }

        if (q.ClippedSamples > MaxClippedSamples)
        {
            Warn("clipping", $"{q.ClippedSamples} samples touch the loudest possible level, so the clip may sound distorted.");
        }

        if (q.SpeechLevelDbfs < MinSpeechDbfs)
        {
            Warn("too_quiet", $"The speech level is about {q.SpeechLevelDbfs:0.0} dBFS, below the {MinSpeechDbfs:0.0} dBFS floor. The clip is quiet.");
        }

        if (q.LevelSpreadDb is { } spread && spread > MaxLevelSpreadDb)
        {
            Warn("uneven_volume", $"The loudest and the quietest line differ by {spread:0.0} dB, so the volume is not consistent.");
        }
    }

    /// <summary>Read the 44-byte header the studio writes (mono, 16-bit PCM). False for any other file, which is
    /// then simply not analysed.</summary>
    public static bool TryReadCanonicalWav(byte[] wav, out int sampleRate, out int dataOffset, out int dataLength)
    {
        sampleRate = 0;
        dataOffset = 0;
        dataLength = 0;
        if (wav.Length < 46
            || wav[0] != (byte)'R' || wav[1] != (byte)'I' || wav[2] != (byte)'F' || wav[3] != (byte)'F'
            || wav[8] != (byte)'W' || wav[9] != (byte)'A' || wav[10] != (byte)'V' || wav[11] != (byte)'E'
            || wav[12] != (byte)'f' || wav[13] != (byte)'m' || wav[14] != (byte)'t' || wav[15] != (byte)' '
            || wav[36] != (byte)'d' || wav[37] != (byte)'a' || wav[38] != (byte)'t' || wav[39] != (byte)'a')
        {
            return false;
        }

        var formatTag = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20, 2));
        var channels = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22, 2));
        var bits = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34, 2));
        if (formatTag != 1 || channels != 1 || bits != 16)
        {
            return false;
        }

        var rate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24, 4));
        var declared = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40, 4));
        var available = wav.Length - 44;
        if (rate < 8000 || rate > 96000 || declared <= 0)
        {
            return false;
        }

        sampleRate = rate;
        dataOffset = 44;
        dataLength = Math.Min(declared, available) / 2 * 2;
        return dataLength > 0;
    }

    /// <summary>Measure a clip from its stored WAV file (an older clip made before the checks existed, or a
    /// verification of a stored one). Null when the file is not a WAV the studio wrote. The line-by-line level
    /// spread is not known from the file alone, so it stays empty.</summary>
    public static PlacementAudioQuality? AnalyseWav(byte[] wav, int words, string checkedAt)
    {
        if (!TryReadCanonicalWav(wav, out var sampleRate, out var offset, out var length))
        {
            return null;
        }
        return Analyse(wav, offset, length, sampleRate, words, null, checkedAt, "recomputed_from_file");
    }
}

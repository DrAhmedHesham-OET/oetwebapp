using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Measured properties of one uploaded recording. Every value is measured from
/// the uploaded bytes, never a placeholder. Where a property genuinely cannot be
/// measured for a container (clipping inside compressed audio), it stays null and
/// the provenance label says so, so the rating path flags partial metrics
/// instead of inventing them.
/// </summary>
public sealed class PlacementAudioMetrics
{
    /// <summary>Real duration from the container headers (WAV/MP4/WebM); null when unparsed.</summary>
    [JsonPropertyName("duration_sec")] public double? DurationSec { get; set; }

    /// <summary>Fraction of samples at or near full scale (WAV only).</summary>
    [JsonPropertyName("clipping_ratio")] public double? ClippingRatio { get; set; }

    /// <summary>Fraction of frames above a speech-energy gate (WAV only).</summary>
    [JsonPropertyName("speech_ratio")] public double? SpeechRatio { get; set; }

    /// <summary>"wav" | "mp4" | "webm" | "unknown".</summary>
    [JsonPropertyName("container")] public string Container { get; set; } = "unknown";

    /// <summary>"pcm_analysis" (all measured) | "container_probe" (duration only) | "unparsed".</summary>
    [JsonPropertyName("metrics_provenance")] public string MetricsProvenance { get; set; } = "unparsed";

    [JsonPropertyName("size_bytes")] public long SizeBytes { get; set; }
}

/// <summary>Server-side probing of candidate recordings (port of audio_probe.rs).
/// The extension the client claims is never trusted: the container is detected
/// from the bytes.</summary>
public static class PlacementAudioProbe
{
    /// <summary>File extension for the real container ("wav", "m4a", "webm"), or
    /// null when the bytes are not an accepted recording format.</summary>
    public static string? ExtensionForBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12) return null;
        if (data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
            && data[8] == (byte)'W' && data[9] == (byte)'A' && data[10] == (byte)'V' && data[11] == (byte)'E')
        {
            return "wav";
        }
        if (data[4] == (byte)'f' && data[5] == (byte)'t' && data[6] == (byte)'y' && data[7] == (byte)'p')
        {
            return "m4a";
        }
        if (data[0] == 0x1A && data[1] == 0x45 && data[2] == 0xDF && data[3] == 0xA3)
        {
            return "webm";
        }
        return null;
    }

    public static PlacementAudioMetrics Probe(byte[] data)
    {
        var size = (long)data.Length;
        var span = new ReadOnlySpan<byte>(data);
        var ext = ExtensionForBytes(span);

        if (ext == "wav")
        {
            return ProbeWav(span, size);
        }

        if (ext == "m4a")
        {
            var duration = ProbeMp4Duration(span);
            return new PlacementAudioMetrics
            {
                DurationSec = duration,
                Container = "mp4",
                MetricsProvenance = duration.HasValue ? "container_probe" : "unparsed",
                SizeBytes = size,
            };
        }

        if (ext == "webm")
        {
            var duration = ProbeWebmDuration(span);
            return new PlacementAudioMetrics
            {
                DurationSec = duration,
                Container = "webm",
                MetricsProvenance = duration.HasValue ? "container_probe" : "unparsed",
                SizeBytes = size,
            };
        }

        // A bare EBML header is still reported as webm (unparsed), as the engine did.
        if (data.Length >= 4 && data[0] == 0x1A && data[1] == 0x45 && data[2] == 0xDF && data[3] == 0xA3)
        {
            return new PlacementAudioMetrics { Container = "webm", MetricsProvenance = "unparsed", SizeBytes = size };
        }

        return new PlacementAudioMetrics { Container = "unknown", MetricsProvenance = "unparsed", SizeBytes = size };
    }

    // ── WAV: full PCM analysis ───────────────────────────────────────────────

    private static PlacementAudioMetrics ProbeWav(ReadOnlySpan<byte> data, long size)
    {
        if (!TryParseWavPcm16(data, out var sampleRate, out var channels, out var samples))
        {
            return new PlacementAudioMetrics { Container = "wav", MetricsProvenance = "unparsed", SizeBytes = size };
        }

        // Clipping: samples at or near full scale (|s| >= 32500).
        double? clippingRatio = null;
        if (samples.Length > 0)
        {
            var clipped = 0;
            foreach (var s in samples)
            {
                if (Math.Abs((int)s) >= 32_500) clipped++;
            }
            clippingRatio = (double)clipped / samples.Length;
        }

        // Speech activity: 20 ms frames, adaptive energy gate (max of 15% of the
        // p90 frame RMS and an absolute floor). Crude but honest.
        var frameLen = Math.Max((int)(sampleRate / 50), 1) * Math.Max((int)channels, 1);
        var frameRms = new List<double>();
        for (var start = 0; start < samples.Length; start += frameLen)
        {
            var end = Math.Min(start + frameLen, samples.Length);
            var count = end - start;
            if (count <= 0) continue;

            double sum = 0;
            for (var i = start; i < end; i++) sum += samples[i];
            var mean = sum / count;

            double variance = 0;
            for (var i = start; i < end; i++)
            {
                var d = samples[i] - mean;
                variance += d * d;
            }
            frameRms.Add(Math.Sqrt(variance / count));
        }

        double? speechRatio = null;
        if (frameRms.Count > 0)
        {
            var sorted = frameRms.ToArray();
            Array.Sort(sorted);
            var p90Index = (int)Math.Min(sorted.Length * 0.9, sorted.Length - 1);
            var p90 = sorted[p90Index];
            var gate = Math.Max(p90 * 0.15, 120.0);
            var voiced = 0;
            foreach (var r in frameRms)
            {
                if (r > gate) voiced++;
            }
            speechRatio = (double)voiced / frameRms.Count;
        }

        double? duration = null;
        if (sampleRate > 0 && channels > 0)
        {
            duration = samples.Length / ((double)sampleRate * channels);
        }

        return new PlacementAudioMetrics
        {
            DurationSec = duration,
            ClippingRatio = clippingRatio,
            SpeechRatio = speechRatio,
            Container = "wav",
            MetricsProvenance = "pcm_analysis",
            SizeBytes = size,
        };
    }

    /// <summary>PCM16 samples plus sample rate and channel count from a RIFF/WAVE
    /// file with the standard fmt/data chunk layout.</summary>
    private static bool TryParseWavPcm16(ReadOnlySpan<byte> data, out uint sampleRate, out ushort channels, out short[] samples)
    {
        sampleRate = 0;
        channels = 0;
        samples = Array.Empty<short>();
        if (data.Length < 44) return false;

        var pos = 12; // skip RIFF header + "WAVE"
        ushort bits = 0;
        ushort pcmFormat = 0;
        while (pos + 8 <= data.Length)
        {
            var chunkLen = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 4, 4));
            var bodyStart = pos + 8;
            // Reject a chunk that runs past the end of the file.
            if (chunkLen > (uint)(data.Length - bodyStart)) return false;
            var len = (int)chunkLen;
            var body = data.Slice(bodyStart, len);

            var isFmt = data[pos] == (byte)'f' && data[pos + 1] == (byte)'m' && data[pos + 2] == (byte)'t' && data[pos + 3] == (byte)' ';
            var isData = data[pos] == (byte)'d' && data[pos + 1] == (byte)'a' && data[pos + 2] == (byte)'t' && data[pos + 3] == (byte)'a';

            if (isFmt)
            {
                if (body.Length < 16) return false;
                pcmFormat = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(0, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(2, 2));
                sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(4, 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(14, 2));
            }
            else if (isData)
            {
                if (pcmFormat == 1 && bits == 16 && channels > 0)
                {
                    var count = body.Length / 2;
                    samples = new short[count];
                    for (var i = 0; i < count; i++)
                    {
                        samples[i] = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(i * 2, 2));
                    }
                    return true;
                }
                return false; // compressed or non-16-bit WAV: no PCM analysis
            }

            pos = bodyStart + len + (len & 1); // chunks are word-aligned
        }
        return false;
    }

    // ── MP4 / M4A: moov > mvhd duration ──────────────────────────────────────

    private static double? ProbeMp4Duration(ReadOnlySpan<byte> data)
    {
        long pos = 0;
        while (pos + 8 <= data.Length)
        {
            var size = (long)BinaryPrimitives.ReadUInt32BigEndian(data.Slice((int)pos, 4));
            var isMoov = data[(int)pos + 4] == (byte)'m' && data[(int)pos + 5] == (byte)'o'
                && data[(int)pos + 6] == (byte)'o' && data[(int)pos + 7] == (byte)'v';

            long boxSize;
            long header;
            if (size == 1)
            {
                if (pos + 16 > data.Length) return null;
                var big = BinaryPrimitives.ReadUInt64BigEndian(data.Slice((int)pos + 8, 8));
                if (big > (ulong)data.Length) return null;
                boxSize = (long)big;
                header = 16;
            }
            else
            {
                boxSize = size;
                header = 8;
            }

            if (boxSize == 0 || boxSize < header) return null; // "to end of file" or corrupt

            var bodyStart = pos + header;
            if (isMoov)
            {
                var end = Math.Min(pos + boxSize, (long)data.Length);
                if (bodyStart > end) return null;
                return FindMvhdDuration(data.Slice((int)bodyStart, (int)(end - bodyStart)));
            }
            pos += boxSize;
        }
        return null;
    }

    private static double? FindMvhdDuration(ReadOnlySpan<byte> data)
    {
        long pos = 0;
        while (pos + 8 <= data.Length)
        {
            var size = (long)BinaryPrimitives.ReadUInt32BigEndian(data.Slice((int)pos, 4));
            var header = size == 1 ? 16L : 8L;
            if (size == 0) return null;
            var isMvhd = data[(int)pos + 4] == (byte)'m' && data[(int)pos + 5] == (byte)'v'
                && data[(int)pos + 6] == (byte)'h' && data[(int)pos + 7] == (byte)'d';

            if (isMvhd)
            {
                var bodyStart = pos + header;
                var end = Math.Min(pos + size, (long)data.Length);
                if (bodyStart > end) return null;
                var body = data.Slice((int)bodyStart, (int)(end - bodyStart));
                if (body.Length == 0) return null;

                var version = body[0];
                if (version == 1 && body.Length >= 32)
                {
                    var timescale = (double)BinaryPrimitives.ReadUInt32BigEndian(body.Slice(20, 4));
                    var duration = (double)BinaryPrimitives.ReadUInt64BigEndian(body.Slice(24, 8));
                    return timescale > 0.0 ? duration / timescale : null;
                }
                if (version == 0 && body.Length >= 20)
                {
                    var timescale = (double)BinaryPrimitives.ReadUInt32BigEndian(body.Slice(12, 4));
                    var duration = (double)BinaryPrimitives.ReadUInt32BigEndian(body.Slice(16, 4));
                    return timescale > 0.0 ? duration / timescale : null;
                }
                return null;
            }

            if (size < header) return null;
            pos += size;
        }
        return null;
    }

    // ── WebM / MKV: EBML Segment > Info > Duration ───────────────────────────

    private const uint IdSegment = 0x18538067;
    private const uint IdInfo = 0x1549A966;
    private const uint IdTimecodeScale = 0x002AD7B1;
    private const uint IdDuration = 0x4489;

    private static double? ProbeWebmDuration(ReadOnlySpan<byte> data)
    {
        if (!TryFindEbmlChild(data, IdSegment, out var seg)) return null;
        if (!TryFindEbmlChild(seg, IdInfo, out var info)) return null;

        ulong timecodeScaleNs = 1_000_000; // EBML default
        double? durationScale = null;
        long pos = 0;
        while (pos < info.Length)
        {
            if (!TryReadEbmlElement(info, pos, out var id, out var body)) break;
            if (id == IdTimecodeScale)
            {
                if (body.Length <= 8)
                {
                    ulong v = 0;
                    foreach (var b in body) v = (v << 8) | b;
                    if (v > 0) timecodeScaleNs = v;
                }
            }
            else if (id == IdDuration)
            {
                if (body.Length == 4)
                {
                    durationScale = BinaryPrimitives.ReadSingleBigEndian(body);
                }
                else if (body.Length == 8)
                {
                    durationScale = BinaryPrimitives.ReadDoubleBigEndian(body);
                }
                else
                {
                    durationScale = null;
                }
            }
            if (!TryNextEbmlOffset(info, pos, out pos)) break;
        }

        if (!durationScale.HasValue) return null;
        return durationScale.Value * timecodeScaleNs / 1_000_000_000.0;
    }

    /// <summary>Find the element with <paramref name="id"/> among the sequential
    /// EBML elements in <paramref name="data"/>.</summary>
    private static bool TryFindEbmlChild(ReadOnlySpan<byte> data, uint id, out ReadOnlySpan<byte> body)
    {
        long pos = 0;
        while (pos < data.Length)
        {
            if (!TryReadEbmlElement(data, pos, out var childId, out var childBody)) break;
            if (childId == id)
            {
                body = childBody;
                return true;
            }
            if (!TryNextEbmlOffset(data, pos, out pos)) break;
        }
        body = default;
        return false;
    }

    private static bool TryReadEbmlElement(ReadOnlySpan<byte> data, long offset, out uint id, out ReadOnlySpan<byte> body)
    {
        id = 0;
        body = default;
        if (offset < 0 || offset >= data.Length) return false;
        var rest = data.Slice((int)offset);

        if (!TryReadEbmlIdLen(rest, out id, out var idLen)) return false;
        if (!TryReadEbmlVint(rest.Slice(idLen), out var size, out var sizeLen)) return false;

        long bodyStart = idLen + sizeLen;
        long end = size.HasValue ? bodyStart + size.Value : rest.Length;
        end = Math.Min(end, rest.Length);
        if (bodyStart > end) return false;
        body = rest.Slice((int)bodyStart, (int)(end - bodyStart));
        return true;
    }

    private static bool TryReadEbmlIdLen(ReadOnlySpan<byte> data, out uint id, out int len)
    {
        id = 0;
        len = 0;
        if (data.Length == 0) return false;
        var first = data[0];
        len = BitOperations.LeadingZeroCount((uint)first) - 24 + 1;
        if (len > 4 || data.Length < len) return false;
        uint value = first;
        for (var i = 1; i < len; i++) value = (value << 8) | data[i];
        id = value;
        return true;
    }

    /// <summary>EBML data-size vint. A null size is the unknown-size marker.</summary>
    private static bool TryReadEbmlVint(ReadOnlySpan<byte> data, out long? size, out int len)
    {
        size = null;
        len = 0;
        if (data.Length == 0) return false;
        var first = data[0];
        len = BitOperations.LeadingZeroCount((uint)first) - 24 + 1;
        if (len > 8 || data.Length < len) return false;

        // len == 8 consumes every bit of the first byte as the length descriptor.
        var mask = len >= 8 ? 0 : 0xFF >> len;
        ulong v = (ulong)(first & mask);
        for (var i = 1; i < len; i++) v = (v << 8) | data[i];

        var maxForLen = (1UL << (7 * len)) - 1;
        if (v == maxForLen)
        {
            size = null;
            return true;
        }
        size = v > long.MaxValue ? long.MaxValue : (long)v;
        return true;
    }

    private static bool TryNextEbmlOffset(ReadOnlySpan<byte> data, long offset, out long next)
    {
        next = 0;
        if (offset < 0 || offset >= data.Length) return false;
        var rest = data.Slice((int)offset);
        if (!TryReadEbmlIdLen(rest, out _, out var idLen)) return false;
        if (!TryReadEbmlVint(rest.Slice(idLen), out var size, out var sizeLen)) return false;
        long bodyStart = idLen + sizeLen;
        next = size.HasValue ? offset + bodyStart + size.Value : data.Length;
        return next > offset;
    }
}

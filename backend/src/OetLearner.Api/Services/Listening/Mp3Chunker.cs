namespace OetLearner.Api.Services.Listening;

/// <summary>One slice of an audio file and how many seconds of sound it holds.</summary>
public sealed record AudioPiece(byte[] Bytes, double Seconds);

/// <summary>
/// Cuts an MP3 into pieces of about a given length at frame boundaries, without decoding it. A speech recogniser reads each
/// piece on its own, so a long silence (the 90 seconds a Part C extract leaves for reading the questions) cannot make it
/// lose its place for the rest of the file. A file that is not a plain MP3 stream, or is short, comes back whole.
/// </summary>
public static class Mp3Chunker
{
    /// <summary>A last piece shorter than this is joined to the piece before it.</summary>
    private const double MinimumLastPieceSeconds = 8;

    private const int MaximumPieces = 120;

    // Bitrates in kbps by index; 0 (free format) and 15 (invalid) are not supported.
    private static readonly int[] V1L1 = { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448, 0 };
    private static readonly int[] V1L2 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384, 0 };
    private static readonly int[] V1L3 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 };
    private static readonly int[] V2L1 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256, 0 };
    private static readonly int[] V2L23 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 };

    private static readonly int[] RatesV1 = { 44100, 48000, 32000 };
    private static readonly int[] RatesV2 = { 22050, 24000, 16000 };
    private static readonly int[] RatesV25 = { 11025, 12000, 8000 };

    /// <param name="audio">The whole file.</param>
    /// <param name="targetSeconds">About how much sound each piece holds.</param>
    /// <param name="knownSeconds">The file's duration when it is recorded elsewhere; only used for a file that comes back whole.</param>
    public static IReadOnlyList<AudioPiece> Split(byte[] audio, double targetSeconds, double? knownSeconds = null)
    {
        AudioPiece[] Whole(double seconds) => new[] { new AudioPiece(audio, seconds > 0 ? seconds : knownSeconds ?? 0) };

        if (audio.Length < 4096 || targetSeconds < 5) return Whole(0);

        var first = FindFrame(audio, SkipId3v2(audio), 65536);
        if (first < 0) return Whole(0);

        var cuts = new List<(int End, double Seconds)>();
        var position = first;
        var sinceCut = 0d;
        var total = 0d;
        var frames = 0;
        while (position < audio.Length)
        {
            if (!TryReadFrame(audio, position, out var length, out var seconds) || position + length > audio.Length)
            {
                var next = FindFrame(audio, position + 1, 8192);
                if (next < 0) break;
                position = next;
                continue;
            }

            position += length;
            sinceCut += seconds;
            total += seconds;
            frames++;
            if (sinceCut >= targetSeconds)
            {
                cuts.Add((position, sinceCut));
                sinceCut = 0;
            }
        }

        // The walk must have reached the end of the stream (a trailing tag is fine); a file that stops making sense in the
        // middle is not cut at all, rather than cut into pieces that do not add up to the file.
        var unparsed = audio.Length - position;
        if (frames < 20 || unparsed > Math.Max(512, audio.Length / 50)) return Whole(0);
        if (total < targetSeconds * 1.5 || cuts.Count == 0) return Whole(total);

        // What is left after the last cut (a short tail, or only a trailing tag) belongs to the piece before it.
        if (sinceCut < MinimumLastPieceSeconds)
        {
            var last = cuts[^1];
            cuts[^1] = (audio.Length, last.Seconds + sinceCut);
        }
        else
        {
            cuts.Add((audio.Length, sinceCut));
        }

        if (cuts.Count > MaximumPieces) return Whole(total);

        var pieces = new List<AudioPiece>(cuts.Count);
        var from = 0;
        foreach (var (end, seconds) in cuts)
        {
            pieces.Add(new AudioPiece(audio.AsSpan(from, end - from).ToArray(), seconds));
            from = end;
        }

        return pieces;
    }

    /// <summary>The offset of the first byte after an ID3v2 tag at the start of the file (0 when there is none).</summary>
    private static int SkipId3v2(byte[] data)
    {
        if (data.Length < 10 || data[0] != 'I' || data[1] != 'D' || data[2] != '3') return 0;
        var size = ((data[6] & 0x7F) << 21) | ((data[7] & 0x7F) << 14) | ((data[8] & 0x7F) << 7) | (data[9] & 0x7F);
        var footer = (data[5] & 0x10) != 0 ? 10 : 0;
        var end = 10 + size + footer;
        return end < data.Length ? end : 0;
    }

    /// <summary>
    /// The first offset at or after <paramref name="from"/> (within <paramref name="maxScan"/> bytes) where a frame header is
    /// followed by another frame header, or by the end of the file. One header alone is not trusted: its four bytes can occur in the sound data.
    /// </summary>
    private static int FindFrame(byte[] data, int from, int maxScan)
    {
        var last = (int)Math.Min((long)data.Length - 4, (long)Math.Max(0, from) + maxScan);
        for (var i = Math.Max(0, from); i <= last; i++)
        {
            if (data[i] != 0xFF || !TryReadFrame(data, i, out var length, out _)) continue;
            var next = i + length;
            if (next == data.Length || (next + 4 <= data.Length && TryReadFrame(data, next, out _, out _))) return i;
        }

        return -1;
    }

    private static bool TryReadFrame(byte[] data, int position, out int length, out double seconds)
    {
        length = 0;
        seconds = 0;
        if (position < 0 || position + 4 > data.Length) return false;
        if (data[position] != 0xFF || (data[position + 1] & 0xE0) != 0xE0) return false;

        var versionBits = (data[position + 1] >> 3) & 0x3; // 0 = MPEG 2.5, 2 = MPEG 2, 3 = MPEG 1
        var layerBits = (data[position + 1] >> 1) & 0x3; // 1 = Layer III, 2 = Layer II, 3 = Layer I
        if (versionBits == 1 || layerBits == 0) return false;

        var bitrateIndex = (data[position + 2] >> 4) & 0xF;
        var rateIndex = (data[position + 2] >> 2) & 0x3;
        if (bitrateIndex == 0 || bitrateIndex == 15 || rateIndex == 3) return false;
        var padding = (data[position + 2] >> 1) & 1;

        var mpeg1 = versionBits == 3;
        var layer = 4 - layerBits;
        var kbps = layer switch
        {
            1 => (mpeg1 ? V1L1 : V2L1)[bitrateIndex],
            2 => (mpeg1 ? V1L2 : V2L23)[bitrateIndex],
            _ => (mpeg1 ? V1L3 : V2L23)[bitrateIndex],
        };
        var sampleRate = (mpeg1 ? RatesV1 : versionBits == 2 ? RatesV2 : RatesV25)[rateIndex];
        var samples = layer switch { 1 => 384, 2 => 1152, _ => mpeg1 ? 1152 : 576 };

        length = layer == 1
            ? (12 * kbps * 1000 / sampleRate + padding) * 4
            : (layer == 2 || mpeg1 ? 144 : 72) * kbps * 1000 / sampleRate + padding;
        if (length < 4) return false;
        seconds = samples / (double)sampleRate;
        return true;
    }
}

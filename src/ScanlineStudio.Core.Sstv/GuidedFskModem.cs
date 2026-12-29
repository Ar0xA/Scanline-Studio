namespace ScanlineStudio.Core.Sstv;

/// <summary>Experimental file-only companion to ordinary FSK-ID. This is a new protocol.
/// Neither the ordinary encoder nor the live decoder calls it. See Help → Guided QSO wire format.</summary>
public static class GuidedFskModem
{
    public const int Pilot = 0x977;
    public const int Version = 2;
    private const int ZeroHz = 1500;
    private const int OneHz = 1700;
    private const int Phases = 8;
    private const int GapChips = 20;
    private const int PrefixBits = 15;
    private const int HeaderBits = 46;
    private const int FixedBits = 78;
    private const int MaxBits = 270;
    private const byte Erasure = 2;

    public readonly record struct Candidate(byte[] Bytes, int Bits, int Start);

    private static void CheckRate(int rate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rate, 8000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, 96000);
    }

    // 100 chips/s. Round cumulative endpoints to nearest sample, ties up, including
    // phase offsets in eighths of a chip. A rounded fixed stride drifts at 11025 Hz.
    private static int At(int chip, int rate, int offset = 0) =>
        (int)(((long)(chip * Phases + offset) * rate + 50 * Phases) / (100 * Phases));

    public static float[] Encode(ReadOnlySpan<byte> packet, int bits, int sampleRate)
    {
        CheckRate(sampleRate);
        if (bits is < FixedBits or > MaxBits || packet.Length != (bits + 7) / 8)
            throw new ArgumentOutOfRangeException(nameof(bits));
        var samples = new float[At(2 * (GapChips + bits), sampleRate)];
        var index = At(GapChips, sampleRate);
        var phase = 0d;
        for (var chip = 0; chip < 2 * bits; chip++)
        {
            var bit = chip / 2;
            var symbol = ((packet[bit / 8] >> (7 - bit % 8)) & 1) ^ (chip & 1);
            var step = Math.Tau * (symbol == 0 ? ZeroHz : OneHz) / sampleRate;
            var end = At(GapChips + chip + 1, sampleRate);
            while (index < end)
            {
                samples[index++] = (float)(0.65 * Math.Sin(phase));
                phase += step;
                if (phase >= Math.Tau) phase -= Math.Tau;
            }
        }
        return samples;
    }

    /// <summary>Search up to 30 seconds of mono PCM for candidate packets. A candidate
    /// is untrusted until the higher layer verifies its CRC, fields and context.</summary>
    public static IReadOnlyList<Candidate> FindFrames(ReadOnlySpan<float> samples, int sampleRate)
    {
        CheckRate(sampleRate);
        if (samples.Length > 30 * sampleRate) throw new ArgumentOutOfRangeException(nameof(samples));
        var frames = new List<Candidate>();
        var low = 2 * Math.Cos(Math.Tau * ZeroHz / sampleRate);
        var high = 2 * Math.Cos(Math.Tau * OneHz / sampleRate);
        var chips = new byte[samples.Length * 100 / sampleRate + 1];
        for (var offset = 0; offset < Phases; offset++)
        {
            var count = 0;
            var start = At(0, sampleRate, offset);
            while (true)
            {
                var end = At(count + 1, sampleRate, offset);
                // Removing TX spacing can shift the final rounded boundary by one
                // sample because rounding a difference and subtracting rounded
                // endpoints need not agree. Never synthesize missing audio.
                if (end > samples.Length + 1) break;
                end = Math.Min(end, samples.Length);
                chips[count++] = Classify(samples[start..end], low, high);
                start = end;
            }
            // Try both Manchester alignments. Never skip over a candidate based on
            // an unverified length, which could hide a second, valid packet.
            for (var i = 0; i + 2 * FixedBits <= count; i++)
            {
                var remaining = chips.AsSpan(i, count - i);
                if (Read(remaining, 0, PrefixBits) != (Pilot << 3 | Version)) continue;
                var source = Read(remaining, HeaderBits - 10, 5);
                var destination = Read(remaining, HeaderBits - 5, 5);
                if (source is < 1 or > 16 || destination is < 0 or > 16) continue;
                var bits = FixedBits + 6 * (source + destination);
                if (remaining.Length < 2 * bits) continue;
                var bytes = new byte[(bits + 7) / 8];
                var valid = true;
                for (var j = 0; j < bits; j++)
                {
                    var value = Read(remaining, j, 1);
                    if (value < 0)
                    {
                        valid = false;
                        break;
                    }
                    bytes[j / 8] |= (byte)(value << (7 - j % 8));
                }
                if (valid) frames.Add(new(bytes, bits, At(i, sampleRate, offset)));
            }
        }
        return frames;
    }

    private static int Read(ReadOnlySpan<byte> chips, int bit, int count)
    {
        var result = 0;
        for (var i = bit * 2; i < (bit + count) * 2; i += 2)
        {
            if ((chips[i] ^ chips[i + 1]) != 1) return -1;
            result = (result << 1) | chips[i];
        }
        return result;
    }

    // Goertzel power in the two orthogonal bins. Reject weak, broadband and
    // mixed-tone windows instead of guessing erasures during Manchester decoding.
    private static byte Classify(ReadOnlySpan<float> window, double low, double high)
    {
        double a = 0, b = 0, c = 0, d = 0, power = 0;
        foreach (var sample in window)
        {
            (a, b) = (sample + low * a - b, a);
            (c, d) = (sample + high * c - d, c);
            power += (double)sample * sample;
        }
        var zero = a * a + b * b - low * a * b;
        var one = c * c + d * d - high * c * d;
        var peak = Math.Max(zero, one);
        if (!double.IsFinite(peak) || power < 1e-8 * window.Length ||
            peak < 0.22 * power * window.Length || peak < 3 * Math.Min(zero, one)) return Erasure;
        return zero > one ? (byte)0 : (byte)1;
    }
}

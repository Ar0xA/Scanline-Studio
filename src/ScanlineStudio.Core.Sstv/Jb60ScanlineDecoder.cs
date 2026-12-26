using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using static ScanlineStudio.Core.Sstv.Jb60Pair;

namespace ScanlineStudio.Core.Sstv;

/// <summary>One receiver per picture. A pair's predictor depends on the mean luminance on both sides.</summary>
internal sealed class Jb60ScanlineDecoder : IScanlineDecoder
{
    private Jb60Pair? _previous;
    private byte[]? _before;
    private int _nextRow;

    public int RowsPerTransmissionLine => 2;

    public void DecodeLine(SstvModeDefinition mode, int sampleRate, int lineStartSample, int lineIndex,
        PixelSampleReader reader, Rgb24[] pixels)
    {
        var current = new Jb60Pair();
        var slot = 0;
        var pitch = SlotMs * sampleRate / 1000;
        var origin = 2.08 * sampleRate / 1000;
        foreach (var scan in current.Scans())
        {
            for (var k = 0; k < scan.Length; k++)
            {
                var edge = Math.Round(origin + slot++ * pitch, MidpointRounding.AwayFromZero);
                var index = lineStartSample + (int)Math.Ceiling(edge + pitch / 2);
                var hz = (reader.ReadBare(index - 1, index) + reader.ReadBare(index, index + 1)) / 2;
                scan[k] = QsColor.Level(hz);
            }
        }

        // A replay can start anywhere in the staging buffer. Never predict across a gap.
        var previous = lineIndex == _nextRow ? _previous : null;
        if (previous is not null)
        {
            Render(previous, _before!, current.Luma, pixels, lineIndex - 2);
        }

        // Show a provisional pair immediately. Replicating the edge also finishes the final pair.
        _before = previous?.Luma ?? current.Luma;
        Render(current, _before, current.Luma, pixels, lineIndex);
        _previous = current;
        _nextRow = lineIndex + 2;
    }

    private static void Render(Jb60Pair pair, byte[] before, byte[] after, Rgb24[] pixels, int row)
    {
        Span<float> expanded = stackalloc float[pair.Detail.Length];
        for (var k = 0; k < expanded.Length; k++)
        {
            var u = Math.Clamp((pair.Detail[k] - 128) / 127f, -1, 1);
            expanded[k] = MathF.CopySign(127 * MathF.Pow(MathF.Abs(u), 1 / 0.6f), u);
        }

        Span<byte> upper = stackalloc byte[Width];
        Span<byte> lower = stackalloc byte[Width];
        for (var x = 0; x < Width; x++)
        {
            var (left, right, t) = Neighbours(x, expanded.Length);
            var delta = expanded[left] * (1 - t) + expanded[right] * t + (before[x] - after[x]) / 8f;
            upper[x] = Quantize(pair.Luma[x] + delta);
            lower[x] = Quantize(pair.Luma[x] - delta);
        }

        WriteRow(upper, pair, pixels.AsSpan(row * Width, Width));
        WriteRow(lower, pair, pixels.AsSpan((row + 1) * Width, Width));
    }

    private static void WriteRow(ReadOnlySpan<byte> luma, Jb60Pair pair, Span<Rgb24> pixels)
    {
        Span<byte> cr = stackalloc byte[Width];
        Span<byte> cb = stackalloc byte[Width];
        Upsample(luma, pair.Cr, cr);
        Upsample(luma, pair.Cb, cb);
        for (var x = 0; x < Width; x++)
        {
            pixels[x] = QsColor.ToRgb(luma[x], cr[x], cb[x]);
        }
    }

    private static (int Left, int Right, float Fraction) Neighbours(int x, int count)
    {
        var position = (x + 0.5) / ((double)Width / count) - 0.5;
        var left = (int)Math.Floor(position);
        return (Math.Max(0, left), Math.Min(count - 1, left + 1), (float)(position - left));
    }

    private static void Upsample(ReadOnlySpan<byte> luma, byte[] samples, Span<byte> output)
    {
        Span<float> means = stackalloc float[samples.Length];
        for (var j = 0; j < samples.Length; j++)
        {
            var (start, end) = Footprint(j, samples.Length);
            var sum = 0;
            for (var x = start; x < end; x++)
            {
                sum += luma[x];
            }

            means[j] = (float)sum / (end - start);
        }

        for (var x = 0; x < Width; x++)
        {
            var (left, right, t) = Neighbours(x, samples.Length);
            var a = (1 - t) * (0.02f + Guide(luma[x] - means[left]));
            var b = t * (0.02f + Guide(luma[x] - means[right]));
            output[x] = Quantize((a * samples[left] + b * samples[right]) / (a + b));
        }
    }
}

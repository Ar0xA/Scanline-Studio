using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using static ScanlineStudio.Core.Sstv.Jb60Pair;

namespace ScanlineStudio.Core.Sstv;

internal sealed class Jb60ScanlineEncoder : IScanlineEncoder
{
    public int RowsPerTransmissionLine => 2;

    public IEnumerable<(double FrequencyHz, double DurationMs)> GenerateLine(SstvModeDefinition mode, IImageSource image, int lineIndex)
    {
        var pair = Encode(image, lineIndex);
        // No sync before the first pair. QSSTV holds its first pixel through the initial porch.
        yield return (lineIndex == 0 ? QsColor.Frequency(pair.Luma[0]) : 1500, 2.08);
        foreach (var scan in pair.Scans())
        {
            foreach (var level in scan)
            {
                yield return (QsColor.Frequency(level), SlotMs);
            }
        }

        yield return (1200, 20);
    }

    private static float LumaOf(Rgb24 p) => (30 * p.R + 59 * p.G + 11 * p.B) / 100f;

    private static byte PairMean(IImageSource image, int row, int x) =>
        Quantize((LumaOf(image.GetScanline(row)[x]) + LumaOf(image.GetScanline(row + 1)[x])) / 2);

    private static Jb60Pair Encode(IImageSource image, int row)
    {
        var pair = new Jb60Pair();
        var upper = image.GetScanline(row);
        var lower = image.GetScanline(row + 1);
        Span<float> luma = stackalloc float[Width];
        Span<float> residual = stackalloc float[Width];
        Span<float> cr = stackalloc float[Width];
        Span<float> cb = stackalloc float[Width];
        for (var x = 0; x < Width; x++)
        {
            var a = LumaOf(upper[x]);
            var b = LumaOf(lower[x]);
            luma[x] = (a + b) / 2;
            pair.Luma[x] = Quantize(luma[x]);
            // The decoder only has quantized neighbours. Chroma uses the unrounded mean.
            var before = PairMean(image, Math.Max(0, row - 2), x);
            var after = PairMean(image, Math.Min(image.Height - 2, row + 2), x);
            residual[x] = (a - b) / 2 - (before - after) / 8f;
            cr[x] = ((upper[x].R + lower[x].R) / 2f - luma[x]) / 1.4f + 127.5f;
            cb[x] = ((upper[x].B + lower[x].B) / 2f - luma[x]) / 1.78f + 127.5f;
        }

        for (var k = 0; k < pair.Detail.Length; k++)
        {
            var (start, end) = Footprint(k, pair.Detail.Length);
            var sum = 0f;
            for (var x = start; x < end; x++)
            {
                sum += residual[x];
            }

            var mean = sum / (end - start);
            var compressed = 127 * MathF.Pow(Math.Min(MathF.Abs(mean), 127) / 127, 0.6f);
            pair.Detail[k] = Quantize(128 + MathF.CopySign(compressed, mean));
        }

        Downsample(cr, luma, pair.Cr);
        Downsample(cb, luma, pair.Cb);
        return pair;
    }

    private static void Downsample(ReadOnlySpan<float> input, ReadOnlySpan<float> luma, byte[] output)
    {
        Span<byte> raw = stackalloc byte[output.Length];
        for (var k = 0; k < raw.Length; k++)
        {
            var (start, end) = Footprint(k, raw.Length);
            var anchor = luma[(start + end - 1) / 2];
            var weighted = 0f;
            var total = 0f;
            for (var x = start; x < end; x++)
            {
                var weight = 10f + Guide(luma[x] - anchor);
                weighted += weight * input[x];
                total += weight;
            }

            raw[k] = Quantize(weighted / total);
        }

        // Five-tap pre-emphasis reads the unmodified slot values, repeating the edges.
        for (var k = 0; k < raw.Length; k++)
        {
            output[k] = Quantize(1.698f * raw[k]
                - 0.2133f * (raw[Math.Max(0, k - 1)] + raw[Math.Min(raw.Length - 1, k + 1)])
                - 0.1357f * (raw[Math.Max(0, k - 2)] + raw[Math.Min(raw.Length - 1, k + 2)]));
        }
    }
}

namespace ScanlineStudio.Core.Sstv;

/// <summary>QSSTV-Experimental 10.3, modejb60.cpp. One 190 µs slot per sample in wire order.</summary>
internal sealed class Jb60Pair
{
    // The expected sync peak is only 0.6 ms from the right edge. A peak in bin zero
    // represents a small positive shift, not a jump back to the previous pair.
    internal static int NearestOffset(int delta, double period) =>
        delta < -period / 2 ? (int)(delta + period) : delta;

    internal const int Width = 640;
    internal const double SlotMs = 0.190;
    internal byte[] Luma { get; } = new byte[Width];
    internal byte[] Detail { get; } = new byte[144];
    internal byte[] Cr { get; } = new byte[224];
    internal byte[] Cb { get; } = new byte[176];

    internal IEnumerable<byte[]> Scans()
    {
        yield return Luma;
        yield return Detail;
        yield return Cr;
        yield return Cb;
    }

    // The box covers every column touched by this slot, including fractional edge columns.
    internal static (int Start, int End) Footprint(int slot, int count) =>
        (slot * Width / count, ((slot + 1) * Width + count - 1) / count);

    internal static byte Quantize(float value) =>
        (byte)Math.Clamp(MathF.Round(value, MidpointRounding.AwayFromZero), 0, 255);

    internal static float Guide(float difference)
    {
        var x = Quantize(MathF.Abs(difference)) / 20f;
        return MathF.Exp(-x * x);
    }
}

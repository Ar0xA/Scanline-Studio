using ScanlineStudio.Abstractions.Imaging;

namespace ScanlineStudio.Core.Sstv;

/// <summary>QSSTV-Experimental 10.3 full-range components (modebase.cpp). YONIQ modes use their own studio levels.</summary>
internal static class QsColor
{
    internal static double Frequency(byte level) => 1500 + level * 800.0 / 255;

    internal static byte Level(double frequency) =>
        (byte)Math.Clamp(128 + Math.Round((frequency - 1900) * 255 / 800, MidpointRounding.AwayFromZero), 0, 255);

    internal static Rgb24 ToRgb(int y, int cr, int cb) => new(
        (byte)Math.Clamp((100 * y + 140 * cr - 17850) / 100, 0, 255),
        (byte)Math.Clamp((100 * y - 71 * cr - 33 * cb + 13260) / 100, 0, 255),
        (byte)Math.Clamp((100 * y + 178 * cb - 22695) / 100, 0, 255));
}

using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Core.Audio;
using ScanlineStudio.Core.Imaging;

namespace ScanlineStudio.Core.Sstv.Tests;

public sealed class Jb60InteropTests
{
    private static readonly SstvModeDefinition Mode = SstvModeRegistry.Jb60;

    [Fact]
    public void UpstreamVisAndColourBars_DecodeAcrossChunkBoundaries()
    {
        Assert.Same(Mode, SstvModeRegistry.FindByFullVisByte(0x66));
        Assert.Null(SstvModeRegistry.FindByFullVisByte(0x66 ^ 0x80));
        var (samples, rate) = WavFile.Read(Path.Combine(AppContext.BaseDirectory, "Fixtures", "jb60-qs10.3.wav"));
        var decoder = new AnalogFmSstvDecoder(rate);
        var detected = new List<SstvModeDefinition>();
        decoder.ModeDetected += detected.Add;
        DecodedImageUpdate? last = null;
        decoder.LineDecoded += u => last = u;
        for (var start = 0; start < samples.Length; start += 509)
        {
            decoder.PushSamples(samples.AsSpan(start, Math.Min(509, samples.Length - start)).ToArray());
        }

        Assert.Same(Mode, Assert.Single(detected));
        Assert.NotNull(last);
        Assert.True(last.Line >= 4);
        // Allow 10 levels for demodulation, quantisation and the colour matrix at bar centres.
        for (var y = 0; y < 4; y++)
        {
            var row = last.Image.GetScanline(y);
            for (var i = 0; i < 8; i++)
            {
                var pixel = row[(2 * i + 1) * Mode.ImageWidth / 16];
                Assert.InRange(Math.Abs(pixel.R - ((i & 2) == 0 ? 255 : 0)), 0, 10);
                Assert.InRange(Math.Abs(pixel.G - ((i & 4) == 0 ? 255 : 0)), 0, 10);
                Assert.InRange(Math.Abs(pixel.B - ((i & 1) == 0 ? 255 : 0)), 0, 10);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(18)] // delay picture 1.5 ms relative to VIS at 12 kHz
    public void UpstreamAlternatingRows_PreserveVerticalDetailAndHorizontalRegistration(int shift)
    {
        var (samples, rate) = WavFile.Read(Path.Combine(AppContext.BaseDirectory, "Fixtures", "jb60-pairs.wav"));
        const int start = 26520; // 0.5 s silence + 0.8 s preamble + 0.91 s VIS
        var decoder = new AnalogFmSstvDecoder(rate);
        DecodedImageUpdate? last = null;
        decoder.LineDecoded += u => last = u;
        decoder.PushSamples(samples.AsMemory(0, start));
        if (shift > 0)
        {
            decoder.PushSamples(Enumerable.Repeat(samples[start], shift).ToArray());
        }

        decoder.PushSamples(samples.AsMemory(start));
        Assert.NotNull(last);
        int[] levels = [40, 80, 190, 130, 60, 150, 90, 120, 210, 180, 60, 70];
        for (var y = 0; y < levels.Length; y++)
        {
            var row = last.Image.GetScanline(y);
            Assert.InRange(Math.Abs(row[160].G - levels[y]), 0, 6);
            Assert.InRange(Math.Abs(row[480].G - (255 - levels[y])), 0, 6);
        }

        // Allow two slots on either side of the edge for the video filter.
        Assert.True(last.Image.GetScanline(0)[318].G < 128);
        Assert.True(last.Image.GetScanline(0)[322].G > 128);
    }

    [Fact]
    public void LateSyncAcrossZero_UsesNearestPairOnLockAndReplay()
    {
        Assert.Equal(6, Jb60Pair.NearestOffset(-2464, 2470));
        Assert.Equal(-6, ReplayOriginCalculator.AdjustPosition(0, 2464, 2470, Mode, 12, 10000));
        Assert.Equal(-4, Jb60Pair.NearestOffset(-4, 2470));
    }

    [Fact]
    public void FinalPair_ReplicatesEdgeAndDiscontinuousReplayDropsOldPredictor()
    {
        var decoder = new Jb60ScanlineDecoder();
        var output = new Rgb24[Mode.ImageWidth * Mode.ImageHeight];
        void Pair(int row, int luma)
        {
            // Fixed neutral D/Cr/Cb. L ends at 123.68 ms. Values chosen at integral level
            // offsets from neutral to avoid rounding ambiguities.
            var reader = new PixelSampleReader(i => i < 12368 ? 1900 + (luma - 128) * 800.0 / 255 : 1900,
                1, 24704, 1500, false);
            decoder.DecodeLine(Mode, 100000, 0, row, reader, output);
        }

        Pair(492, 64);
        Pair(494, 192);
        Assert.Equal(176, output[494 * 640 + 300].R);
        Assert.Equal(208, output[495 * 640 + 300].R);
        Pair(4, 80);
        Assert.Equal(80, output[4 * 640 + 300].R);
        Pair(6, 160);
        Assert.Equal(70, output[4 * 640 + 300].R);
        Assert.Equal(90, output[5 * 640 + 300].R);
    }

    [Fact]
    public void FirstSecondAndLastPairs_MatchUpstreamTransmitter()
    {
        var pixels = new Rgb24[Mode.ImageWidth * Mode.ImageHeight];
        for (var y = 0; y < Mode.ImageHeight; y++)
        {
            for (var x = 0; x < Mode.ImageWidth; x++)
            {
                pixels[y * Mode.ImageWidth + x] = new Rgb24(
                    (byte)((3 * x + 23 * y) & 255), (byte)((11 * x + 9 * y) & 255), (byte)((7 * x + 67 * y) & 255));
            }
        }

        var source = new ArrayImageSource(Mode.ImageWidth, Mode.ImageHeight, pixels);
        var encoder = ScanlineCodecFactory.CreateEncoder(Mode.ColorEncoding);
        var expected = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "jb60-tx.bin"));
        var index = 0;
        foreach (var row in new[] { 0, 2, Mode.ImageHeight - 2 })
        {
            var line = encoder.GenerateLine(Mode, source, row).ToArray();
            Assert.Equal(1186, line.Length);
            Assert.Equal(247.04, line.Sum(s => s.DurationMs), 6);
            Assert.Equal((1200.0, 20.0), line[^1]);
            Assert.Equal((row == 0 ? line[1].FrequencyHz : 1500.0, 2.08), line[0]);
            foreach (var (frequency, duration) in line.Where(s => s.DurationMs < 1))
            {
                Assert.Equal(0.190, duration, 8);
                // Reference float Hz converted to nearest 8-bit level. Compare to 0.001 Hz.
                Assert.InRange(Math.Abs(frequency - (1500 + expected[index++] * 800.0 / 255)), 0, 0.001);
            }
        }

        Assert.Equal(expected.Length, index);
        var end = AnalogFmSstvEncoder.GenerateFrequencySegments(Mode, source, encoder, StationIdTransmitOptions.None)
            .TakeLast(7).ToArray();
        Assert.Equal((1200.0, 20.0), end[0]);
        Assert.Equal((1500.0, 2.08), end[1]);
    }
}

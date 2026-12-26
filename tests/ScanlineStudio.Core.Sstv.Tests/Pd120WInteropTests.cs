using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Core.Audio;
using ScanlineStudio.Core.Imaging;

namespace ScanlineStudio.Core.Sstv.Tests;

public sealed class Pd120WInteropTests
{
    private static readonly SstvModeDefinition Mode = SstvModeRegistry.Pd120W;

    [Fact]
    public void UpstreamVisAndColourBars_DecodeAcrossChunkBoundaries()
    {
        Assert.Same(Mode, SstvModeRegistry.FindByFullVisByte(0x65));
        Assert.Null(SstvModeRegistry.FindByFullVisByte(0x65 ^ 0x80));
        var (samples, rate) = WavFile.Read(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pd120w-qs10.3.wav"));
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

    [Fact]
    public void ShortReplayLine_KeepsTheLastMidpointInsideTheBuffer()
    {
        const int rate = 11024;
        var samples = Enumerable.Repeat(1900.0, (int)(rate * 0.60576)).ToArray();
        var reader = new PixelSampleReader(i => samples[i], 1, samples.Length, 1500, false);
        var output = new Rgb24[2 * Mode.ImageWidth];
        new YCbCrLinePairedScanlineDecoder().DecodeLine(Mode, rate, 0, 0, reader, output);
        Assert.Equal(new Rgb24(128, 127, 128), output[^1]);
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
        var expected = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pd120w-tx.bin"));
        var index = 0;
        foreach (var row in new[] { 0, 2, Mode.ImageHeight - 2 })
        {
            var line = encoder.GenerateLine(Mode, source, row).ToArray();
            Assert.Equal(3074, line.Length);
            Assert.Equal(605.76, line.Sum(s => s.DurationMs), 6);
            Assert.Equal((1200.0, 20.0), line[0]);
            Assert.Equal((1500.0, 2.08), line[1]);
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
        Assert.Equal((1500.0, 500.0), end[2]);
    }
}

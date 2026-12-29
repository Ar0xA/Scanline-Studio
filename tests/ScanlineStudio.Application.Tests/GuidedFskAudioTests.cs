using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Core.Imaging;
using ScanlineStudio.Core.Sstv;

namespace ScanlineStudio.Application.Tests;

/// <summary>Isolated compatibility probe, never used for radio output. Checks the current
/// Scanline analogue decoder only. CW tones here are input, not a CW decode test.</summary>
public sealed class GuidedFskAudioTests
{
    private const int Rate = 11025;
    private const int Block = 1024;
    private static SstvModeDefinition Mode => SstvModeRegistry.Mn73;

    private static async Task<float[]> Picture(string station, bool extra, string? nr = null)
    {
        var image = new ArrayImageSource(Mode.ImageWidth, Mode.ImageHeight,
            Enumerable.Repeat(new Rgb24(128, 64, 200), Mode.ImageWidth * Mode.ImageHeight).ToArray());
        var settings = new StationIdTransmitOptions
        {
            FskIdEnabled = true, Callsign = station, NrRstText = extra ? "595123" : nr,
            CwEnabled = extra, CwResolvedText = extra ? "DE " + station : "",
        };
        var samples = new List<float>();
        await foreach (var chunk in new AnalogFmSstvEncoder(Rate).EncodeBatchedAsync(Mode, image, settings))
            samples.AddRange(chunk.ToArray());
        return samples.ToArray();
    }

    private static float[] Burst()
    {
        // Preserve the rejected v1 waveform as a negative control for the v2 receiver.
        byte[] trial = [0xD5, 0x32, 0x63, 0x45, 0x62, 0x1B, 0x74, 0x61, 0xDE, 0x4B, 0x12, 0xE3, 0x9E, 0xB5, 0x80, 0x0B, 0xA0, 0xC0];
        var result = new List<float>();
        var phase = 0d;
        var milliseconds = 0;
        void Tone(int hz, int ms)
        {
            milliseconds += ms;
            // Round cumulative endpoints to nearest sample, midpoint away from zero.
            var end = (milliseconds * Rate + 500) / 1000;
            while (result.Count < end)
            {
                result.Add((float)(0.65 * Math.Sin(phase)));
                phase = (phase + Math.Tau * hz / Rate) % Math.Tau;
            }
        }
        Tone(2100, 100);
        Tone(1900, 22);
        for (var i = 0; i < 138; i++)
        {
            var one = (trial[i / 8] & (128 >> (i % 8))) != 0;
            Tone(one ? 1900 : 2100, 22);
            Tone(one ? 2100 : 1900, 22);
        }
        Tone(2100, 100);
        return result.ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryIdAndNextPictureSurviveAnOfflineTrial(bool extra)
    {
        var first = await Picture("W1AW", extra);
        var second = await Picture("DL2XYZ", false);
        Assert.Null(GuidedFskPacket.DecodeWave(first.AsSpan(^(10 * Rate)..), Rate));
        var burst = Burst();
        Assert.Null(GuidedFskPacket.DecodeWave(burst, Rate));
        var baseline = Receive(first, [], second, extra);
        var control = Receive(first, new float[burst.Length], second, extra);
        var experiment = Receive(first, burst, second, extra);
        Assert.InRange(Math.Abs(control - baseline), 0, 1);
        Assert.InRange(Math.Abs(experiment - control), 0, 1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("595123")]
    [InlineData("595ABC")]
    public async Task CompanionDoesNotReplaceAnOrdinaryIdOrDelayTheNextPicture(string? nr)
    {
        var first = await Picture("W1AW", false, nr);
        var second = await Picture("DL2XYZ", false);
        var packet = new GuidedFskPacket(0x23456, new(QsoTurn.Report, "W1AW", "DL2XYZ", "574"));
        var tail = first[^(4 * Rate)..];
        var burst = packet.EncodeWave(Rate);
        Assert.Null(GuidedFskPacket.DecodeWave(tail, Rate));
        Assert.Equal(packet, GuidedFskPacket.DecodeWave([.. tail, .. burst, .. second[..Rate]], Rate));
        var control = Receive(first, [], second, false, nr);
        var extended = Receive(first, burst, second, false, nr);
        Assert.InRange(Math.Abs(extended - control), 0, 1);
    }

    private static int Receive(float[] first, float[] between, float[] second, bool extra, string? nr = null)
    {
        using var decoder = new AnalogFmSstvDecoder(Rate) { StationIdDecodeEnabled = true };
        var starts = new List<(long Sequence, string Id, int Anchor)>();
        var complete = new HashSet<long>();
        var ids = new List<FskStationIdDecodedInfo>();
        var cursor = 0;
        var restarts = 0;
        decoder.ModeDetected += mode => starts.Add((decoder.ReceptionSequence, mode.Id, cursor - decoder.AnchorLagSamples));
        decoder.DecodeRestarted += _ => restarts++;
        decoder.LineDecoded += line =>
        {
            if (line.Line >= Mode.ImageHeight - 2) complete.Add(decoder.ReceptionSequence);
        };
        decoder.StationIdDecoded += ids.Add;
        void Feed(float[] audio)
        {
            for (var i = 0; i < audio.Length; i += Block)
            {
                var chunk = audio.AsMemory(i, Math.Min(Block, audio.Length - i));
                cursor += chunk.Length;
                decoder.PushSamples(chunk);
            }
        }
        Feed(first);
        Feed(between);
        Assert.Single(starts);
        Assert.Contains(1L, complete);
        var boundary = cursor;
        Feed(second);
        Feed(new float[Rate * 2]);
        Assert.Equal(0, restarts);
        Assert.Equal([(1L, Mode.Id), (2L, Mode.Id)], starts.Select(s => (s.Sequence, s.Id)));
        Assert.Contains(2L, complete);
        Assert.Equal(2, complete.Count);
        var expected = new List<FskStationIdDecodedInfo> { new("W1AW", ReceptionSequence: 1) };
        if (nr == "595ABC") expected.Add(new(NrText: "ABC", ReceptionSequence: 1));
        if (extra || nr == "595123") expected.Add(new(CompactNr: 123, ReceptionSequence: 1));
        expected.Add(new("DL2XYZ", ReceptionSequence: 2));
        Assert.Equal(expected, ids);
        return starts[1].Anchor - boundary;
    }
}

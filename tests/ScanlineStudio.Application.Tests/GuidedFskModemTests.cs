using ScanlineStudio.Core.Sstv;

namespace ScanlineStudio.Application.Tests;

public sealed class GuidedFskModemTests
{
    // Independent long-division vector from scripts/guided_fsk_vectors.py.
    private static byte[] Report => [0x97, 0x74, 0x63, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E,
        0xB0, 0x85, 0x18, 0x62, 0x8F, 0x58, 0x00, 0xFE, 0x4C];
    private static GuidedFskPacket Expected => new(0x23456, new(QsoTurn.Report, "DL2XYZ", "PA1ABC", "574"));

    // Independent inverse mapping from sample index to chip, with phase from
    // absolute time. Exact integer cycles per chip at 8000 and 48000 samples/s.
    private static float[] Reference(int rate, int prefix, double offset, double noise)
    {
        var random = new Random(111);
        var audio = new float[prefix + 3 * rate + 77];
        var bytes = Report;
        for (var n = 0; n < 3 * rate; n++)
        {
            var chip = n * 100 / rate;
            var bit = (bytes[chip / 16] & (128 >> (chip / 2 % 8))) != 0;
            var hz = (bit ^ (chip % 2 == 1) ? 1700 : 1500) + offset;
            audio[prefix + n] = (float)(0.65 * Math.Sin(Math.Tau * hz * n / rate + (noise == 0 ? 0 : 1.31))
                + noise * (2 * random.NextDouble() - 1));
        }
        return audio;
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(48000)]
    public void EncoderMatchesIndependentWaveformWithinOneMillionthOfFullScale(int rate)
    {
        var actual = Expected.EncodeWave(rate);
        Assert.Equal(34 * rate / 10, actual.Length);
        var reference = Reference(rate, 0, 0, 0);
        var maxError = 0f;
        for (var i = 0; i < actual.Length; i++)
        {
            var n = i - rate / 5;
            var sample = n >= 0 && n < 3 * rate ? reference[n] : 0f;
            maxError = Math.Max(maxError, Math.Abs(actual[i] - sample));
        }
        Assert.InRange(maxError, 0, 1e-6f);
    }

    [Theory]
    [InlineData(8000, 0, 0)]
    [InlineData(8000, 117, -25)]
    [InlineData(48000, 473, 25)]
    [InlineData(48000, 582, -12)]
    public void ArbitraryPhaseNoiseAndOffset(int rate, int prefix, int offset)
    {
        Assert.Equal(Expected, GuidedFskPacket.DecodeWave(Reference(rate, prefix, offset, 0.1), rate));
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(11025)]
    [InlineData(44100)]
    [InlineData(96000)]
    public void LongestPacketKeepsClockAndDoesNotRequireSilenceInCapture(int rate)
    {
        var packet = new GuidedFskPacket(0x3ffff, new(QsoTurn.ConfirmAndReport,
            "PA1ABCDEFGHIJKLM", "DL2ABCDEFGHIJK/P", "111", true, "595"));
        var wav = packet.EncodeWave(rate);
        var gap = rate / 5;
        Assert.Equal(58 * rate / 10, wav.Length);
        Assert.Equal(packet, GuidedFskPacket.DecodeWave(wav.AsSpan(gap, wav.Length - 2 * gap), rate));
        Assert.Null(GuidedFskPacket.DecodeWave(wav.AsSpan(0, wav.Length - gap - rate / 100), rate));
    }

    [Fact]
    public void RemovingRoundedGuardDoesNotLoseLastChipAtFractionalRate()
    {
        var packet = new GuidedFskPacket(123, new(QsoTurn.Cq, "PA1ABC", null));
        var samples = packet.EncodeWave(8003);
        Assert.Equal(packet, GuidedFskPacket.DecodeWave(samples.AsSpan(1601, 19847 - 1601), 8003));
    }

    [Fact]
    public void CorruptOrAmbiguousAudioDoesNotOfferAReport()
    {
        const int rate = 11025;
        var wave = Expected.EncodeWave(rate);
        var other = (Expected with { Token = 0 }).EncodeWave(rate);
        Assert.Null(GuidedFskPacket.DecodeWave([.. wave, .. wave], rate));
        Assert.Null(GuidedFskPacket.DecodeWave([.. wave, .. other], rate));
        var corrupt = Report;
        corrupt[4] ^= 0x40;
        Assert.Null(GuidedFskPacket.DecodeWave(GuidedFskModem.Encode(corrupt, 150, rate), rate));
        wave.AsSpan(rate, rate / 25).Clear();
        Assert.Null(GuidedFskPacket.DecodeWave(wave, rate));
        Assert.Null(GuidedFskPacket.DecodeWave(new float[rate * 6], rate));
        Assert.Throws<ArgumentOutOfRangeException>(() => Expected.EncodeWave(7999));
        Assert.Throws<ArgumentOutOfRangeException>(() => GuidedFskPacket.DecodeWave([], 96001));
        Assert.Throws<ArgumentOutOfRangeException>(() => GuidedFskPacket.DecodeWave(new float[rate * 30 + 1], rate));
    }
}

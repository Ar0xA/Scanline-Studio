namespace ScanlineStudio.Application.Tests;

public sealed class GuidedFskExperimentTests
{
    private const string A = "PA1ABC";
    private const string B = "DL2XYZ";
    private const int Token = 0x23456;

    // Fixed vectors from an independent Python integer and polynomial long-division
    // implementation. The last byte contains zero padding excluded from CRC and tones.
    private static readonly (QsoCard Card, int Bits, byte[] Bytes)[] Examples =
    [
        (new(QsoTurn.Cq, A, null), 114, [0xD5, 0x32, 0x23, 0x45, 0x63, 0x03, 0x08, 0x51, 0x86, 0x28, 0xC0, 0x00, 0x15, 0x2E, 0xC0]),
        (new(QsoTurn.Report, B, A, "574"), 150, [0xD5, 0x32, 0x63, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xB0, 0x85, 0x18, 0x62, 0x8F, 0x58, 0x03, 0xDB, 0x7C]),
        (new(QsoTurn.ConfirmAndReport, A, B, "585", true, "574"), 150, [0xD5, 0x32, 0xA3, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xEB, 0x73, 0x59, 0x23, 0xAC]),
        (new(QsoTurn.ConfirmAndClose, B, A, null, true, "585"), 150, [0xD5, 0x32, 0xE3, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xB0, 0x85, 0x18, 0x62, 0x8C, 0x03, 0x73, 0x7A, 0xEC]),
        (new(QsoTurn.Final73, A, B), 150, [0xD5, 0x33, 0x23, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xE8, 0x00, 0x00, 0x10, 0x1C]),
    ];

    [Fact]
    public void IndependentVectorsMatchBothWaysAndAnySingleBitCorruptionFails()
    {
        foreach (var (card, bits, bytes) in Examples)
        {
            var packet = new GuidedFskExperiment(Token, card);
            Assert.Equal(bits, packet.Length);
            Assert.Equal(bytes, packet.Pack());
            Assert.Equal(packet, GuidedFskExperiment.Unpack(bytes, bits));
            Assert.Equal(2 * bits, packet.Manchester().Length);
            for (var i = 0; i < bytes.Length * 8; i++)
            {
                var altered = bytes.ToArray();
                altered[i / 8] ^= (byte)(128 >> (i % 8));
                Assert.Null(GuidedFskExperiment.Unpack(altered, bits));
            }
            for (var count = 0; count < bits; count++)
                Assert.Null(GuidedFskExperiment.Unpack(bytes[..((count + 7) / 8)], count));
            Assert.Null(GuidedFskExperiment.Unpack([.. bytes, 0], bits));
        }
    }

    [Fact]
    public void ValidErrorChecksDoNotExcuseMalformedFields()
    {
        Assert.Null(GuidedFskExperiment.Unpack([0xD5, 0x32, 0x63, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xB0, 0x85, 0x18, 0x62, 0x8F, 0x88, 0x00, 0xFE, 0x38], 150)); // reserved report 226
        Assert.Null(GuidedFskExperiment.Unpack([0xD5, 0x32, 0xA3, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xEB, 0x70, 0x03, 0x8D, 0x40], 150)); // missing echo
        Assert.Null(GuidedFskExperiment.Unpack([0xD5, 0x32, 0x23, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xE8, 0x00, 0x00, 0xB8, 0x38], 150)); // addressed CQ
        Assert.Null(GuidedFskExperiment.Unpack([0xD5, 0x34, 0x23, 0x45, 0x63, 0x03, 0x08, 0x51, 0x86, 0x28, 0xC0, 0x00, 0x28, 0xC2, 0x00], 114)); // version 2
        Assert.Null(GuidedFskExperiment.Unpack([0xD5, 0x32, 0x63, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xA4, 0xB1, 0x2E, 0x39, 0xEB, 0x58, 0x03, 0xE9, 0x08], 150)); // same station
    }

    [Fact]
    public void MaximumCallsAndEveryRsvRemainDistinct()
    {
        for (var r = 1; r <= 5; r++)
        for (var s = 1; s <= 9; s++)
        for (var v = 1; v <= 5; v++)
        {
            var packet = new GuidedFskExperiment(0x3ffff, new(QsoTurn.Report,
                "PA1ABCDEFGHIJKLM", "DL2ABCDEFGHIJK/P", $"{r}{s}{v}"));
            Assert.Equal(270, packet.Length);
            Assert.Equal(packet, GuidedFskExperiment.Unpack(packet.Pack(), packet.Length));
        }
    }

    [Fact]
    public void WrongTokenIsRejectedEvenWithMatchingCallsAndTurn()
    {
        var caller = GuidedQso.Start(A, true);
        var waiting = caller.AfterSuccessfulSend(caller.Prepare()!);
        var response = new GuidedFskExperiment(Token, Examples[1].Card);
        Assert.NotNull(response.Offer(waiting, Token));
        Assert.Null(response.Offer(waiting, Token - 1));
        Assert.Null(response.Offer(caller, Token));
    }

    [Fact]
    public void TrialPilotContainsShiftedLegacyNarrowSyncAndIsNotClearedForAir()
    {
        var symbols = new GuidedFskExperiment(Token, Examples[0].Card).Manchester();
        int LegacyWord(int offset) => Enumerable.Range(0, 6).Sum(i => symbols[offset + i] << i);
        Assert.Equal(0x25, LegacyWord(0));
        Assert.Equal(0x2d, LegacyWord(17));
    }
}

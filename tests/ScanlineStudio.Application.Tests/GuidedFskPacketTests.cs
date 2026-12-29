namespace ScanlineStudio.Application.Tests;

public sealed class GuidedFskPacketTests
{
    private const string A = "PA1ABC";
    private const string B = "DL2XYZ";
    private const int Token = 0x23456;

    // Fixed vectors from an independent Python integer and polynomial long-division
    // implementation. The last byte contains zero padding excluded from CRC and tones.
    private static readonly (QsoCard Card, int Bits, byte[] Bytes)[] Examples =
    [
        (new(QsoTurn.Cq, A, null), 114, [0x97, 0x74, 0x23, 0x45, 0x63, 0x03, 0x08, 0x51, 0x86, 0x28, 0xC0, 0x00, 0x3F, 0xAD, 0x80]),
        (new(QsoTurn.Report, B, A, "574"), 150, [0x97, 0x74, 0x63, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xB0, 0x85, 0x18, 0x62, 0x8F, 0x58, 0x00, 0xFE, 0x4C]),
        (new(QsoTurn.ConfirmAndReport, A, B, "585", true, "574"), 150, [0x97, 0x74, 0xA3, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xEB, 0x73, 0x5A, 0x06, 0x9C]),
        (new(QsoTurn.ConfirmAndClose, B, A, null, true, "585"), 150, [0x97, 0x74, 0xE3, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xB0, 0x85, 0x18, 0x62, 0x8C, 0x03, 0x70, 0x5F, 0xDC]),
        (new(QsoTurn.Final73, A, B), 150, [0x97, 0x75, 0x23, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xE8, 0x00, 0x03, 0x35, 0x2C]),
    ];

    [Fact]
    public void IndependentVectorsMatchBothWaysAndAnySingleBitCorruptionFails()
    {
        foreach (var (card, bits, bytes) in Examples)
        {
            var packet = new GuidedFskPacket(Token, card);
            Assert.Equal(bits, packet.Length);
            Assert.Equal(bytes, packet.Pack());
            Assert.Equal(packet, GuidedFskPacket.Unpack(bytes, bits));
            Assert.Equal(packet, GuidedFskPacket.DecodeWave(packet.EncodeWave(11025), 11025));
            for (var i = 0; i < bytes.Length * 8; i++)
            {
                var altered = bytes.ToArray();
                altered[i / 8] ^= (byte)(128 >> (i % 8));
                Assert.Null(GuidedFskPacket.Unpack(altered, bits));
            }
            for (var count = 0; count < bits; count++)
                Assert.Null(GuidedFskPacket.Unpack(bytes[..((count + 7) / 8)], count));
            Assert.Null(GuidedFskPacket.Unpack([.. bytes, 0], bits));
        }
    }

    [Fact]
    public void ValidErrorChecksDoNotExcuseMalformedFields()
    {
        Assert.Null(GuidedFskPacket.Unpack([0x97, 0x74, 0x63, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xB0, 0x85, 0x18, 0x62, 0x8F, 0x88, 0x03, 0xDB, 0x08], 150)); // reserved report 226
        Assert.Null(GuidedFskPacket.Unpack([0x97, 0x74, 0xA3, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xEB, 0x70, 0x00, 0xA8, 0x70], 150)); // missing echo
        Assert.Null(GuidedFskPacket.Unpack([0x97, 0x74, 0x23, 0x45, 0x63, 0x1B, 0x08, 0x51, 0x86, 0x28, 0xE4, 0xB1, 0x2E, 0x39, 0xE8, 0x00, 0x03, 0x9D, 0x08], 150)); // addressed CQ
        Assert.Null(GuidedFskPacket.Unpack([0x97, 0x72, 0x23, 0x45, 0x63, 0x03, 0x08, 0x51, 0x86, 0x28, 0xC0, 0x00, 0x02, 0x41, 0x40], 114)); // version 1
        Assert.Null(GuidedFskPacket.Unpack([0x97, 0x74, 0x63, 0x45, 0x63, 0x1A, 0x4B, 0x12, 0xE3, 0x9E, 0xA4, 0xB1, 0x2E, 0x39, 0xEB, 0x58, 0x00, 0xCC, 0x38], 150)); // same station
    }

    [Fact]
    public void MaximumCallsAndEveryRsvRemainDistinct()
    {
        for (var r = 1; r <= 5; r++)
        for (var s = 1; s <= 9; s++)
        for (var v = 1; v <= 5; v++)
        {
            var packet = new GuidedFskPacket(0x3ffff, new(QsoTurn.Report,
                "PA1ABCDEFGHIJKLM", "DL2ABCDEFGHIJK/P", $"{r}{s}{v}"));
            Assert.Equal(270, packet.Length);
            Assert.Equal(packet, GuidedFskPacket.Unpack(packet.Pack(), packet.Length));
        }
    }

    [Fact]
    public void WrongTokenIsRejectedEvenWithMatchingCallsAndTurn()
    {
        var caller = GuidedQso.Start(A, true);
        var waiting = caller.AfterSuccessfulSend(caller.Prepare()!);
        var response = new GuidedFskPacket(Token, Examples[1].Card);
        Assert.NotNull(response.Offer(waiting, B, Token));
        Assert.Null(response.Offer(waiting, B, Token - 1));
        Assert.Null(response.Offer(caller, B, Token));
        Assert.Null(response.Offer(waiting, A, Token));
        Assert.Null(response.Offer(waiting, null, Token));
        Assert.Null(response.Offer(waiting, B, null));
        var cq = new GuidedFskPacket(Token, Examples[0].Card);
        var answering = GuidedQso.Start(B, false);
        Assert.NotNull(cq.Offer(answering, A, null));
        Assert.Null(cq.Offer(answering, A, Token));
    }

    [Fact]
    public void RetiredPilotAndVersionAreNotAccepted()
    {
        // Original v1 CQ, including its correct CRC.
        Assert.Null(GuidedFskPacket.Unpack([0xD5, 0x32, 0x23, 0x45, 0x63, 0x03, 0x08, 0x51, 0x86, 0x28, 0xC0, 0x00, 0x15, 0x2E, 0xC0], 114));
    }
}

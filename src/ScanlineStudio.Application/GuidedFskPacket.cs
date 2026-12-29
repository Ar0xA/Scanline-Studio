using ScanlineStudio.Core.Sstv;

namespace ScanlineStudio.Application;

/// <summary>Experimental Guided QSO companion packet for offline WAV interoperability.
/// It is separate from the standard callsign and NR packets. No radio or station settings.</summary>
public sealed record GuidedFskPacket(int Token, QsoCard Card)
{
    public int Length => 78 + 6 * (Card.From.Length + (Card.To?.Length ?? 0));

    private static bool ValidCall(string value) =>
        value.Length <= 16 && GuidedQso.IsCall(value) && !value.Any(char.IsAsciiLetterLower);

    private bool Valid()
    {
        if (Token is < 0 or >= (1 << 18) || !ValidCall(Card.From)) return false;
        if (Card.Turn == QsoTurn.Cq ? Card.To != null : Card.To == null || !ValidCall(Card.To) || Card.To == Card.From)
            return false;
        var report = Card.Turn is QsoTurn.Report or QsoTurn.ConfirmAndReport;
        var ack = Card.Turn is QsoTurn.ConfirmAndReport or QsoTurn.ConfirmAndClose;
        return Card.Turn is >= QsoTurn.Cq and <= QsoTurn.Final73 && ack == Card.Acknowledges &&
            (report ? GuidedQso.IsReport(Card.Report) : Card.Report == null) &&
            (ack ? GuidedQso.IsReport(Card.Echo) : Card.Echo == null);
    }

    private static int PackReport(string? rsv) =>
        rsv == null ? 0 : 1 + ((rsv[0] - '1') * 9 + (rsv[1] - '1')) * 5 + (rsv[2] - '1');

    private static string? ReadReport(int value)
    {
        if (value == 0) return null;
        value--;
        return $"{1 + value / 45}{1 + value / 5 % 9}{1 + value % 5}";
    }

    private static int Bit(byte[] packet, int i) => (packet[i / 8] >> (7 - i % 8)) & 1;

    private static int Check(byte[] packet, int count)
    {
        var crc = 0xffff;
        for (var i = 0; i < count; i++)
        {
            var top = (crc >> 15) ^ Bit(packet, i);
            crc = (crc << 1) & 0xffff;
            if (top != 0) crc ^= 0x1021;
        }
        return crc;
    }

    public byte[] Pack()
    {
        if (!Valid()) throw new InvalidOperationException("Invalid offline exchange.");
        var bytes = new byte[(Length + 7) / 8];
        var position = 0;
        void Write(int value, int width)
        {
            for (var j = width - 1; j >= 0; j--, position++)
                bytes[position / 8] |= (byte)(((value >> j) & 1) << (7 - position % 8));
        }
        Write(GuidedFskModem.Pilot, 12);
        Write(GuidedFskModem.Version, 3);
        Write((int)Card.Turn, 3);
        Write(Token, 18);
        Write(Card.From.Length, 5);
        Write(Card.To?.Length ?? 0, 5);
        foreach (var c in Card.From + Card.To) Write(c - 32, 6);
        Write(PackReport(Card.Report), 8);
        Write(PackReport(Card.Echo), 8);
        Write(Check(bytes, position), 16);
        return bytes;
    }

    public static GuidedFskPacket? Unpack(byte[] bytes, int length)
    {
        if (length is < 78 or > 270 || bytes.Length != (length + 7) / 8) return null;
        var position = 0;
        int Read(int width)
        {
            var value = 0;
            for (var j = 0; j < width; j++) value = (value << 1) | Bit(bytes, position++);
            return value;
        }
        if (Read(12) != GuidedFskModem.Pilot || Read(3) != GuidedFskModem.Version) return null;
        var turn = (QsoTurn)Read(3);
        var token = Read(18);
        var source = Read(5);
        var dest = Read(5);
        if (source is 0 or > 16 || dest > 16 || length != 78 + 6 * (source + dest)) return null;
        string ReadCall(int count)
        {
            var chars = new char[count];
            for (var j = 0; j < count; j++) chars[j] = (char)(32 + Read(6));
            return new string(chars);
        }
        var from = ReadCall(source);
        var to = dest == 0 ? null : ReadCall(dest);
        var report = Read(8);
        var echo = Read(8);
        if (report > 225 || echo > 225 || Read(16) != Check(bytes, length - 16)) return null;
        if (Read(bytes.Length * 8 - length) != 0) return null;
        var packet = new GuidedFskPacket(token, new(turn, from, to, ReadReport(report), echo != 0, ReadReport(echo)));
        return packet.Valid() ? packet : null;
    }

    /// <summary>A CQ introduces a new token. All later turns require the same token
    /// and an independently decoded ordinary FSK sender on this picture. The returned
    /// state is a proposal only. The operator decides whether to accept it.</summary>
    public GuidedQso? Offer(GuidedQso current, string? ordinarySender, int? expectedToken) =>
        (Card.Turn == QsoTurn.Cq ? expectedToken == null : Token == expectedToken) &&
        Card.From == ordinarySender && Valid() ? current.Accept(Card) : null;

    public float[] EncodeWave(int sampleRate) => GuidedFskModem.Encode(Pack(), Length, sampleRate);

    /// <summary>Decode one bounded tail. Adjacent phase hypotheses can recover the same
    /// burst. Fail closed on a second distinct packet or a second separate burst.</summary>
    public static GuidedFskPacket? DecodeWave(ReadOnlySpan<float> samples, int sampleRate)
    {
        GuidedFskPacket? found = null;
        var start = 0;
        foreach (var candidate in GuidedFskModem.FindFrames(samples, sampleRate))
        {
            if (Unpack(candidate.Bytes, candidate.Bits) is not { } packet) continue;
            if (found != null && (found != packet || Math.Abs(candidate.Start - start) > sampleRate / 100))
                return null;
            if (found == null) start = candidate.Start;
            found = packet;
        }
        return found;
    }
}

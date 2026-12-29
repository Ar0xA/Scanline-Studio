namespace ScanlineStudio.Application.Tests;

// Offline candidate only. No audio, encoder or radio dependency. The trial pilot
// contains shifted legacy sync and is explicitly NOT approved for transmission.
internal sealed record GuidedFskExperiment(int Token, QsoCard Card)
{
    internal const int Pilot = 0xD53;
    private const int Version = 1;
    internal int Length => 78 + 6 * (Card.From.Length + (Card.To?.Length ?? 0));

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

    internal byte[] Pack()
    {
        if (!Valid()) throw new InvalidOperationException("Invalid offline exchange.");
        var bytes = new byte[(Length + 7) / 8];
        var position = 0;
        void Write(int value, int width)
        {
            for (var j = width - 1; j >= 0; j--, position++)
                bytes[position / 8] |= (byte)(((value >> j) & 1) << (7 - position % 8));
        }
        Write(Pilot, 12);
        Write(Version, 3);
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

    internal static GuidedFskExperiment? Unpack(byte[] bytes, int length)
    {
        if (length is < 78 or > 270 || bytes.Length != (length + 7) / 8) return null;
        var position = 0;
        int Read(int width)
        {
            var value = 0;
            for (var j = 0; j < width; j++) value = (value << 1) | Bit(bytes, position++);
            return value;
        }
        if (Read(12) != Pilot || Read(3) != Version) return null;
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
        var packet = new GuidedFskExperiment(token, new(turn, from, to, ReadReport(report), echo != 0, ReadReport(echo)));
        return packet.Valid() ? packet : null;
    }

    internal GuidedQso? Offer(GuidedQso current, int expectedToken) =>
        Token == expectedToken && Valid() ? current.Accept(Card) : null;

    internal byte[] Manchester()
    {
        var packet = Pack();
        var symbols = new byte[2 * Length];
        for (var i = 0; i < Length; i++)
        {
            symbols[2 * i] = (byte)Bit(packet, i);
            symbols[2 * i + 1] = (byte)(symbols[2 * i] ^ 1);
        }
        return symbols;
    }
}

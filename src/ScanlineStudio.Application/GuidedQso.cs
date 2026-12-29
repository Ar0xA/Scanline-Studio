namespace ScanlineStudio.Application;

public enum QsoTurn { Cq, Report, ConfirmAndReport, ConfirmAndClose, Final73, Complete }

/// <summary>Semantic content of one picture. An explicit R may acknowledge a report without repeating its digits.</summary>
public sealed record QsoCard(QsoTurn Turn, string From, string? To, string? Report = null,
    bool Acknowledges = false, string? Echo = null);

/// <summary>One operator's immutable exchange. Only an accepted incoming card or a successful
/// local send advances it. The caller owns reception identity and send attempt correlation.</summary>
public sealed class GuidedQso
{
    private GuidedQso(string station, bool caller, QsoTurn turn, string? peer = null,
        string? sent = null, string? received = null)
    {
        Station = station;
        IsCaller = caller;
        Turn = turn;
        Peer = peer;
        Sent = sent;
        Received = received;
    }

    public string Station { get; }
    public bool IsCaller { get; }
    public QsoTurn Turn { get; }
    public string? Peer { get; }
    public string? Sent { get; }
    public string? Received { get; }
    public bool OurTurn => Turn != QsoTurn.Complete &&
        IsCaller == (Turn is QsoTurn.Cq or QsoTurn.ConfirmAndReport or QsoTurn.Final73);
    public bool CanFinish => Turn is QsoTurn.Final73 or QsoTurn.Complete;

    public static bool IsReport(string? value) =>
        value is [>= '1' and <= '5', >= '1' and <= '9', >= '1' and <= '5'];

    public static bool IsCall(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !string.Equals(value, OperatorSettings.CallsignFallback, StringComparison.OrdinalIgnoreCase) &&
        value.Any(char.IsAsciiLetter) && value.Any(char.IsAsciiDigit) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '/') &&
        value[0] != '/' && value[^1] != '/' && !value.Contains("//", StringComparison.Ordinal);

    public static GuidedQso Start(string station, bool caller)
    {
        if (!IsCall(station)) throw new ArgumentException("Missing or invalid station call.", nameof(station));
        return new(station.ToUpperInvariant(), caller, QsoTurn.Cq);
    }

    public QsoCard? Prepare(string? report = null)
    {
        if (!OurTurn) return null;
        return Turn switch
        {
            QsoTurn.Cq => new(Turn, Station, null),
            QsoTurn.Report when IsReport(report) => new(Turn, Station, Peer, report),
            QsoTurn.ConfirmAndReport when IsReport(report) => new(Turn, Station, Peer, report, true, Received),
            QsoTurn.ConfirmAndClose => new(Turn, Station, Peer, null, true, Received),
            QsoTurn.Final73 => new(Turn, Station, Peer),
            _ => null,
        };
    }

    public GuidedQso AfterSuccessfulSend(QsoCard card)
    {
        if (Prepare(card.Report) != card) throw new InvalidOperationException("Unexpected outgoing card.");
        return new(Station, IsCaller, Turn + 1, Peer, card.Report ?? Sent, Received);
    }

    public GuidedQso? Accept(QsoCard card)
    {
        if (OurTurn || Turn == QsoTurn.Complete || card.Turn != Turn || !IsCall(card.From)) return null;
        var sender = card.From.ToUpperInvariant();
        if (sender == Station || (Peer != null && Peer != sender)) return null;
        if (Turn == QsoTurn.Cq ? card.To != null : !Station.Equals(card.To, StringComparison.OrdinalIgnoreCase))
            return null;

        var needsReport = Turn is QsoTurn.Report or QsoTurn.ConfirmAndReport;
        if (needsReport ? !IsReport(card.Report) : card.Report != null) return null;
        var needsAck = Turn is QsoTurn.ConfirmAndReport or QsoTurn.ConfirmAndClose;
        if (card.Acknowledges != needsAck || (card.Echo != null && (!needsAck || card.Echo != Sent)))
            return null;

        return new(Station, IsCaller, Turn + 1, sender, Sent, card.Report ?? Received);
    }

    public GuidedQso Finish() => CanFinish
        ? new(Station, IsCaller, QsoTurn.Complete, Peer, Sent, Received)
        : throw new InvalidOperationException("Reports have not been acknowledged.");
}
